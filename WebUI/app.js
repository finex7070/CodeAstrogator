/* ===========================================================================
   Code Astrogator — Chat UI (Teil B)
   Vanilla JS. Talks to the C# host exclusively via the §3 message contract,
   or to a built-in mock adapter when no host is present.
   =========================================================================== */
(function () {
  "use strict";

  // -------------------------------------------------------------------------
  // State (single in-memory object — §10)
  // -------------------------------------------------------------------------
  const state = {
    // model, effort, ultracode, permissionMode: per tab (TAB_STATE_KEYS)
    verbosity: "normal", // compact | normal | detailed
    autoAcceptCommands: false, // in acceptEdits mode, also auto-approve Bash/PowerShell/MCP
    reviewEditsInEditor: false, // review file edits inline in the code editor (per-hunk) instead of the chat diff card
    reviewEditsAtTurnEnd: false, // Auto-accept: collect all edits, review the changed files at the end of the turn
    cwd: "",
    limits: { sessionPct: 0, weeklyPct: 0, sessionFetchedAt: null, weeklyFetchedAt: null },
    plan: "",
    themeMode: "auto",
    resolvedTheme: "dark",
    accent: "",              // custom brand color (CSS hex); "" = per-theme default

    loggedIn: true,
    authMode: "oauth",
    activeFile: { name: null, path: null, optionEnabled: true, enabled: true, lines: null }, // active editor tab reference
    // File checkpoints (rewind): {enabled, gitAvailable, decided, retentionDays} from session.init.
    checkpoints: { enabled: false, gitAvailable: false, decided: true, retentionDays: 30 },
  };

  // Replaced in place by the host's `models.list` (§3), which is built from models.json (repo copy,
  // else the one bundled in the VSIX) and filtered to the IDs the installed CLI actually accepts —
  // an ID a CLI does not know fails every turn with `[claude-code:unrecognized_model]`.
  // `primary: true` = top-level row (newest accepted model of its family); the rest live in the
  // "More models" submenu. This static list is only the fallback for the browser mock and for a
  // host that never reports one.
  // Mirrors models.json minus the entries a current CLI may not know yet (Opus 5.5): without a
  // host there is nothing to probe against, so the fallback stays on models every shipped CLI runs.
  const MODELS = [
    { id: "claude-opus-5", label: "Opus 5", family: "opus", primary: true },
    { id: "claude-fable-5-1", label: "Fable 5.1", family: "fable", primary: true },
    { id: "claude-sonnet-5", label: "Sonnet 5", family: "sonnet", primary: true },
    { id: "claude-haiku-4-5", label: "Haiku 4.5", family: "haiku", primary: true },
    { id: "claude-fable-5", label: "Fable 5", family: "fable", primary: false },
    { id: "claude-opus-4-8", label: "Opus 4.8", family: "opus", primary: false },
    { id: "claude-opus-4-7", label: "Opus 4.7", family: "opus", primary: false },
    { id: "claude-opus-4-6", label: "Opus 4.6", family: "opus", primary: false },
    { id: "claude-sonnet-4-6", label: "Sonnet 4.6", family: "sonnet", primary: false },
  ];
  const PERMISSION_LABELS = {
    ask: "Ask",
    acceptEdits: "Auto-accept",
    plan: "Plan",
    bypass: "Bypass",
  };
  // Descriptions for known commands — the CLI reports bare names only.
  const SLASH_DESCRIPTIONS = {
    "/clear": "Clear conversation",
    "/compact": "Compact history",
    "/context": "Show context usage",
    "/model": "Choose model",
    "/init": "Initialize project",
    "/usage": "Show plan usage",
    "/review": "Review a pull request",
    "/security-review": "Security review of changes",
    "/help": "Show help",
    "/login": "Sign in to Claude",
    "/logout": "Sign out of Claude",
  };
  // Static fallback until the CLI reports its real list via `slash.commands`
  // (from the system/init event of the first turn). Mutated in place.
  const SLASH_COMMANDS = [
    { command: "/clear", desc: SLASH_DESCRIPTIONS["/clear"] },
    { command: "/compact", desc: SLASH_DESCRIPTIONS["/compact"] },
    { command: "/model", desc: SLASH_DESCRIPTIONS["/model"] },
    { command: "/init", desc: SLASH_DESCRIPTIONS["/init"] },
    { command: "/help", desc: SLASH_DESCRIPTIONS["/help"] },
    { command: "/login", desc: SLASH_DESCRIPTIONS["/login"] },
    { command: "/logout", desc: SLASH_DESCRIPTIONS["/logout"] },
  ];

  // -------------------------------------------------------------------------
  // DOM refs
  // -------------------------------------------------------------------------
  const $ = (id) => document.getElementById(id);
  const root = $("root");
  const transcript = $("transcript");
  const firstTranscriptInner = $("transcript-inner"); // becomes the first tab's container
  const jumpPill = $("jump-pill");
  // Find in chat (Ctrl+F, see "Find in chat"): matches = Ranges in the active tab's transcript
  const find = { open: false, matches: [], at: -1, timer: null };
  const composer = $("composer");
  const input = $("input");
  const defaultPlaceholder = input.placeholder;
  const suggestionGhost = $("suggestion-ghost");
  const suggestionText = $("suggestion-text");
  const attachmentsEl = $("attachments");
  const turnReviewEl = $("turn-review");
  const notifyStackEl = $("notify-stack");
  const agentsRunningEl = $("agents-running");
  const bgTasksEl = $("bg-tasks");
  const sendBtn = $("btn-send");
  const queueHint = $("queue-hint");
  const QUEUE_HINT_TEXT = queueHint.textContent; // the local queue's hint (the remote prompt reuses the element)
  const QUEUE_HINT_TITLE = queueHint.title;
  const activeFileChip = $("active-file");
  const activeFileName = $("active-file-name");
  const activeFileLines = $("active-file-lines");
  const modelModeBtn = $("btn-modelmode");
  const modelModeLabel = $("modelmode-label");
  const statusbar = $("statusbar");
  const statusDot = $("status-dot");
  const statusText = $("status-text");
  const statusSession = $("status-session");
  const statusWeekly = $("status-weekly");
  const meterSession = $("meter-session");
  const meterWeekly = $("meter-weekly");
  const labelSession = $("label-session");
  const labelWeekly = $("label-weekly");
  const statusContext = $("status-context");
  const meterContext = $("meter-context");
  const labelContext = $("label-context");
  const planBadge = $("plan-badge");
  const planLabel = $("plan-label");
  const overlayLayer = $("overlay-layer");
  const remotePanel = $("remote-panel");
  const remoteStatus = $("remote-status");
  const btnRemoteEnd = $("btn-remote-end");
  const remoteActivity = $("remote-activity");
  const remoteQr = $("remote-qr");
  const remoteLink = $("remote-link");
  const btnRemoteCopy = $("btn-remote-copy");
  const btnRemoteTerminal = $("btn-remote-terminal");

  // -------------------------------------------------------------------------
  // Chat tabs (docs/multi-session-tabs-plan.md). Everything about one conversation lives on its tab
  // object; `T` is the tab the code is working on: the ACTIVE tab, or — while a host message is handled —
  // the tab that message belongs to (`m.tab`). The per-conversation fields of `state` are accessors onto
  // T (see TAB_STATE_KEYS), so state.messages, state.status, … always mean "of the tab in context".
  // Shared DOM (statusbar, composer, the bars above it, the title) shows the active tab only: code that
  // renders it checks isActiveTab(), and the whole chrome is re-rendered on a switch (renderTabChrome).
  // -------------------------------------------------------------------------
  const tabs = [];       // in strip order
  let activeTab = null;  // the tab on screen
  let T = null;          // the tab in context (see above)
  let jumpPillRo = null; // observes every tab's transcript container (set up with the jump pill)

  function createTab(id, inner) {
    if (!inner) {
      inner = document.createElement("div");
      inner.className = "transcript-inner";
      inner.hidden = true;
      transcriptHost.appendChild(inner);
    }
    inner.dataset.tab = id;
    const tab = {
      id,
      inner,                       // this tab's transcript container (only the active one is shown)
      // ↓ the per-conversation part of `state` (accessors, TAB_STATE_KEYS)
      sessionId: null,
      title: "Untitled",
      planMode: false,
      model: activeTab ? activeTab.model : "claude-opus-4-8", // until the tab's session.init
      effort: activeTab ? activeTab.effort : "high",
      ultracode: activeTab ? activeTab.ultracode : false,
      permissionMode: activeTab ? activeTab.permissionMode : "ask",
      activeThinking: null,
      turnReview: { files: [] },   // pending post-turn changed-files review (blocks the next prompt until cleared)
      runningAgents: [],           // Task subagents currently running: [{id, label}] → live spinner list
      tokens: 0,
      contextTokens: 0,            // context size after the last turn (input incl. cache + output)
      contextWindow: 0,            // the model's context-window size (CLI-reported), 0 = unknown
      contextUsage: null,          // the CLI's context breakdown after the last turn (context.usage), null = none yet
      status: "ready",
      remoteActive: false,         // remote-control mode locks composer + transcript
      elsewhere: false,            // Claude works on this chat in another window (chat.elsewhere): nothing can be sent here
      messages: [],                // rendered message records
      attachments: [],             // {id, name}
      rewoundPrompt: "",           // the prompt a conversation rewind put back into the composer
      queued: false,               // the composer's prompt is queued: sent by itself when the running turn ends
      activeAssistant: null,       // {id, textNode, accText, el}
      pendingPermissions: new Set(), // requestIds of open permission/question cards (parallel tool use)
      tasks: [],                   // task tracker: [{id, subject, activeForm, status}] from Task* tool calls
      tasksDismissed: false,       // user closed the tasks banner (re-shown when a NEW task is created)
      expiredCheckpoints: new Set(), // shas the host reported as pruned → button greyed out
      // ↓ formerly module-level variables
      promptSuggestion: "",        // CLI-predicted next prompt (prompt.suggestion), "" = none
      slashCommand: "",            // slash command runSlash put into the composer during a turn (see composerSlash)
      stopRequested: false,        // the user pressed Stop in this turn → a queued prompt is NOT sent at its end
      // tool_use id → task, so a TaskCreate's result can reconcile the provisional id with the real one.
      taskByCreateToolId: Object.create(null),
      taskSeq: 0,
      // A task list belongs to ONE turn: when a turn ends (turnResult), the next TaskCreate starts a
      // fresh list (the previous, worked-through tasks are cleared) instead of appending — so each
      // follow-up prompt shows its own list, not an ever-growing pile.
      taskBatchClosed: false,
      // A turn can emit several `result` events — the main turn total plus one per subagent (Task tool).
      // Subagent results are normally tagged (→ agent footer), but the CLI's tagging is protocol-dependent,
      // so to be safe we keep only ONE turn footer per turn: each turnResult removes the previous turn's
      // footer/divider before rendering the latest (the last result = the real turn total). Reset at the
      // start of the next turn so a completed turn's footer stays put.
      curTurnDivider: null,
      curTurnFooter: null,
      // The footer a follow-up turn (background task reaction) folds into — see turnResult; reset with the transcript.
      footerChain: null,
      lastUserRow: null,           // most recently rendered user bubble — receives checkpoint.created
      backgroundTasks: [],         // the background-task bar's rows (background.tasks)
      atBottom: true,              // the view follows the conversation (see isNearBottom); false once scrolled up
      // ↓ view state kept while the tab is in the background
      scrollTop: 0,
      composer: null,              // saved composer contents {text, selStart, selEnd} while not active
      // ↓ the header strip
      fits: true,                  // there is room for it (fitStrip); else it shows in the history panel
      draftSent: false,            // what the host knows about unsent text / attachments (tab.draft)
      hasWorked: false,            // a turn ran here since the panel opened
    };
    tabs.push(tab);
    if (jumpPillRo) jumpPillRo.observe(inner);
    return tab;
  }

  function tabById(id) {
    for (let i = 0; i < tabs.length; i++) if (tabs[i].id === id) return tabs[i];
    return null;
  }

  /** True when the tab in context is the one on screen — only then may shared DOM be touched. */
  function isActiveTab() { return T === activeTab; }

  /** Runs fn with `tab` as the context tab (restores the previous one afterwards). */
  function inTab(tab, fn) {
    const prev = T;
    const prevWasActive = prev === activeTab; // fn may switch tabs (tabs.state) — then "active" moved on
    T = tab;
    try { return fn(); } finally { T = prevWasActive ? activeTab : prev; }
  }

  const TAB_STATE_KEYS = ["sessionId", "title", "planMode", "model", "effort", "ultracode", "permissionMode", "activeThinking", "turnReview", "runningAgents", "tokens",
    "contextTokens", "contextWindow", "contextUsage", "status", "remoteActive", "messages", "attachments", "queued",
    "activeAssistant", "pendingPermissions", "tasks", "tasksDismissed", "expiredCheckpoints"];
  TAB_STATE_KEYS.forEach((k) => Object.defineProperty(state, k, {
    get() { return T[k]; },
    set(v) { T[k] = v; },
    enumerable: true,
  }));

  // The first tab is the host's first tab ("t1") and uses the transcript container already in the page.
  activeTab = T = createTab("t1", firstTranscriptInner);

  // Notice / announcement banner — content + on/off come from a remote JSON file fetched from
  // the project's GitHub (the "source of truth"), so announcements can be pushed without a VSIX
  // release. Because that means a network call, it is gated behind an explicit user opt-in: on
  // first run a consent popup asks permission to periodically fetch it; the choice is persisted
  // host-side (AstrogatorOptions.NoticeFetch*) and editable in the settings window. The notice file
  // has exactly five fields: { enabled, from, to, title, content } — `from`/`to` are optional
  // ISO date-times bounding the display window, `content` is Markdown. X dismisses for the
  // session only.
  //
  // Fetch policy (when enabled): on each window open fetch the notice and cache it in
  // localStorage, but at most once per NOTICE_MIN_INTERVAL (≥1 h between fetch ATTEMPTS — both
  // success and failure reset the timer). A failed fetch (offline/404/bad JSON) falls back to the
  // last cached notice; if there is none, nothing is shown — and it retries on the next window
  // open (still throttled). When disabled, nothing is fetched or shown at all.
  const noticeBanner = $("notice-banner");
  const noticeText = $("notice-text");
  const noticeClose = $("notice-close");
  if (noticeClose && noticeBanner) {
    noticeClose.addEventListener("click", () => { noticeBanner.hidden = true; });
  }
  const updateBanner = $("update-banner");
  const updateText = $("update-text");
  const updateClose = $("update-close");
  if (updateClose && updateBanner) {
    updateClose.addEventListener("click", () => { updateBanner.hidden = true; });
  }

  // ── tasks banner ───────────────────────────────────────────────────────
  // Tracks the CLI's Task* tool calls (TaskCreate adds, TaskUpdate changes status / deletes) into
  // state.tasks and mirrors them into a collapsible checklist banner. Tasks persist for the whole
  // chat (the CLI numbers them per session) and are cleared on session.init / transcript.load.
  const tasksBanner = $("tasks-banner");
  const tasksHead = $("tasks-head");
  const tasksList = $("tasks-list");
  const tasksCount = $("tasks-count");
  const tasksClose = $("tasks-close");
  if (tasksHead) {
    tasksHead.addEventListener("click", () => { if (tasksBanner) tasksBanner.classList.toggle("collapsed"); });
  }
  if (tasksClose && tasksBanner) {
    tasksClose.addEventListener("click", (e) => {
      e.stopPropagation(); // don't also toggle the collapse on the head
      state.tasksDismissed = true;
      tasksBanner.hidden = true;
    });
  }
  function resetTasks() {
    state.tasks = [];
    for (const k in T.taskByCreateToolId) delete T.taskByCreateToolId[k];
    T.taskSeq = 0;
    T.taskBatchClosed = false;
    state.tasksDismissed = false;
    renderTasksBanner();
  }
  // Live tool.use OR a historic {id, toolName, input} record — both shapes carry id + input.
  function trackTaskTool(name, id, input) {
    if (name === "TaskCreate") taskOnCreate(id, input || {});
    else if (name === "TaskUpdate") taskOnUpdate(input || {});
  }
  function taskOnCreate(toolId, input) {
    if (T.taskBatchClosed) {
      // first TaskCreate of a new turn → replace the previous turn's (finished) list
      state.tasks = [];
      for (const k in T.taskByCreateToolId) delete T.taskByCreateToolId[k];
      T.taskBatchClosed = false;
    }
    T.taskSeq++;
    // Provisional sequential id (matches the CLI's 1-based numbering); reconciled from the result
    // text ("Task #N created…") when that arrives, so deletions/resumes can't desync the mapping.
    const task = {
      id: String(T.taskSeq),
      subject: input.subject || input.activeForm || "Task",
      activeForm: input.activeForm || "",
      status: "pending",
    };
    state.tasks.push(task);
    if (toolId != null) T.taskByCreateToolId[toolId] = task;
    state.tasksDismissed = false; // a new task batch re-shows the banner even if it was dismissed
    renderTasksBanner();
  }
  function reconcileTaskId(toolId, summary) {
    const task = toolId != null ? T.taskByCreateToolId[toolId] : null;
    if (!task) return;
    const m = /#(\d+)/.exec(summary || "");
    if (m) task.id = m[1];
    delete T.taskByCreateToolId[toolId];
    renderTasksBanner();
  }
  function taskOnUpdate(input) {
    if (input.taskId == null) return;
    const id = String(input.taskId);
    let task = state.tasks.filter((t) => t.id === id).pop();
    if (!task) {
      // an update for a task we never saw created (truncated history) → synthesize a row
      task = { id: id, subject: input.subject || ("Task #" + id), activeForm: input.activeForm || "", status: "pending" };
      state.tasks.push(task);
    }
    if (input.subject) task.subject = input.subject;
    if (input.activeForm) task.activeForm = input.activeForm;
    if (input.status === "deleted") {
      state.tasks = state.tasks.filter((t) => t !== task);
    } else if (input.status) {
      task.status = input.status;
    }
    renderTasksBanner();
  }
  function taskMark(status) {
    return status === "completed" ? "☑" : status === "in_progress" ? "◐" : "☐";
  }
  function renderTasksBanner() {
    if (!tasksBanner || !isActiveTab()) return;
    const tasks = state.tasks;
    if (!tasks.length || state.tasksDismissed) { tasksBanner.hidden = true; return; }
    const done = tasks.filter((t) => t.status === "completed").length;
    if (tasksCount) tasksCount.textContent = done + "/" + tasks.length;
    if (tasksList) {
      tasksList.innerHTML = "";
      tasks.forEach((t) => {
        const st = t.status || "pending";
        const row = el("div", "task-item " + st);
        row.appendChild(el("span", "task-mark", taskMark(st)));
        const label = st === "in_progress" && t.activeForm ? t.activeForm : t.subject;
        const text = el("span", "task-text", label);
        text.title = label;
        row.appendChild(text);
        tasksList.appendChild(row);
      });
    }
    tasksBanner.hidden = false;
  }

  // GitHub URLs, both CORS-fetchable from the WebUI. The repo ("owner/repo") + notice branch come
  // from the build-time config file (WebUI/config.js — edit before building); the fallbacks here
  // keep things working if config.js is missing (e.g. isolated browser testing).
  // notice.json (raw.githubusercontent.com sends Access-Control-Allow-Origin: *) drives the
  // announcement banner — edit + push to reach all installed extensions without a release. The
  // update banner reads the latest GitHub *release* (api.github.com is CORS-enabled and the WebView
  // sends its own User-Agent): /releases/latest = newest non-draft/non-prerelease (tag_name, html_url).
  const CPFC_CFG = window.CPFC_CONFIG || {};
  const GITHUB_REPO = CPFC_CFG.githubRepo || "finex7070/CodeAstrogator";
  const NOTICE_BRANCH = CPFC_CFG.noticeBranch || "master";
  const NOTICE_SOURCE_URL =
    "https://raw.githubusercontent.com/" + GITHUB_REPO + "/" + NOTICE_BRANCH + "/notice.json";
  const UPDATE_SOURCE_URL =
    "https://api.github.com/repos/" + GITHUB_REPO + "/releases/latest";

  let bannersEvaluated = false; // run the consent/fetch flow at most once per window load
  let appVersion = "";          // installed extension version (from session.init)
  let hostName = "Visual Studio"; // the program around the panel, as texts name it (session.init)
  let hasEditor = true;         // false in the standalone app: no inline review, no "Insert into editor"
  let stagedUpdateVersion = ""; // set by update.staged — a downloaded update owns the update banner

  // localStorage cache (persists across window opens via the fixed WebView2 user-data folder).
  // Fetch policy for BOTH banners: on each window open fetch from GitHub, but at most once per
  // MIN_INTERVAL (≥1 h between attempts — success AND failure reset the timer). A failed fetch
  // falls back to the last cached value; if none, nothing shows — retried (throttled) next open.
  const MIN_INTERVAL = 60 * 60 * 1000; // ≥1 h between fetch attempts
  const NOTICE_CACHE_KEY = "cpfc.notice.cache", NOTICE_LASTFETCH_KEY = "cpfc.notice.lastFetch";
  const UPDATE_CACHE_KEY = "cpfc.update.cache", UPDATE_LASTFETCH_KEY = "cpfc.update.lastFetch";

  function lsReadJson(key) {
    try { const r = localStorage.getItem(key); return r ? JSON.parse(r) : null; } catch (_e) { return null; }
  }
  function lsWriteJson(key, v) {
    try { localStorage.setItem(key, JSON.stringify(v)); } catch (_e) { /* quota/disabled */ }
  }
  function lsReadTs(key) {
    try { const v = parseInt(localStorage.getItem(key) || "0", 10); return isNaN(v) ? 0 : v; } catch (_e) { return 0; }
  }
  function lsWriteTs(key, v) {
    try { localStorage.setItem(key, String(v)); } catch (_e) { /* quota/disabled */ }
  }

  async function fetchJsonQuietly(url) {
    try {
      const resp = await fetch(url, { cache: "no-store" });
      if (!resp || !resp.ok) return null;
      return await resp.json();
    } catch (_e) {
      return null; // offline / blocked / bad JSON — treat as "nothing"
    }
  }

  // Throttled+cached fetch shared by both banners: fetch when due, else use cache; render(fetched).
  async function fetchThrottledCached(url, lastKey, cacheKey, render) {
    const now = Date.now();
    if (now - lsReadTs(lastKey) >= MIN_INTERVAL) {
      lsWriteTs(lastKey, now); // record the attempt up front so failures are throttled too
      const fetched = await fetchJsonQuietly(url);
      if (fetched) { lsWriteJson(cacheKey, fetched); render(fetched); return; }
      // fetch failed → fall through to the cached copy (if any)
    }
    const cached = lsReadJson(cacheKey);
    if (cached) render(cached);
  }

  // ── announcement banner ──────────────────────────────────────────────────
  /** True when `now` lies within the optional [from, to] window (ISO date-times; blank = open). */
  function noticeWithinWindow(cfg) {
    const now = Date.now();
    if (cfg.from) { const t = Date.parse(cfg.from); if (!isNaN(t) && now < t) return false; }
    if (cfg.to) { const t = Date.parse(cfg.to); if (!isNaN(t) && now > t) return false; }
    return true;
  }
  /** The announcement meant for this program: notice.json has one block for the extension and one for the app. */
  function noticeForHost(file) {
    return (file && file[hasEditor ? "extension" : "standalone"]) || null;
  }
  // Returns true when a banner is now shown (the manual "Check now" reports that back).
  function renderNotice(file) {
    const cfg = noticeForHost(file);
    if (!noticeBanner || !noticeText || !cfg || cfg.enabled !== true) return false;
    if (!noticeWithinWindow(cfg)) return false; // outside the scheduled from/to window
    const title = typeof cfg.title === "string" ? cfg.title.trim() : "";
    const content = typeof cfg.content === "string" ? cfg.content.trim() : "";
    if (!title && !content) return false; // nothing to show
    noticeText.innerHTML = "";
    if (title) {
      const strong = document.createElement("strong");
      strong.textContent = title; // title is plain text
      noticeText.appendChild(strong);
      noticeText.appendChild(document.createTextNode(" "));
    }
    if (content) {
      // content is Markdown (so links work); reuse the transcript renderer. Links keep
      // target="_blank" via renderInline → opened in the system browser by the host.
      noticeText.appendChild(renderMarkdown(content, { refs: false }));
    }
    noticeBanner.hidden = false;
    return true;
  }
  function loadNotice() {
    return fetchThrottledCached(NOTICE_SOURCE_URL, NOTICE_LASTFETCH_KEY, NOTICE_CACHE_KEY, renderNotice);
  }

  // ── update banner ────────────────────────────────────────────────────────
  function parseVer(v) {
    return String(v == null ? "" : v).trim().replace(/^v/i, "").split(".").map((n) => parseInt(n, 10) || 0);
  }
  /** True when remote version is strictly newer than the installed one (numeric, dot-separated). */
  function isNewerVersion(remote, installed) {
    const a = parseVer(remote), b = parseVer(installed);
    const len = Math.max(a.length, b.length);
    for (let i = 0; i < len; i++) {
      const x = a[i] || 0, y = b[i] || 0;
      if (x > y) return true;
      if (x < y) return false;
    }
    return false;
  }
  function renderUpdate(info) {
    if (!updateBanner || !updateText || !info) return false;
    // An update that is already downloaded keeps its "Update ready / Restart now" banner.
    if (stagedUpdateVersion) return false;
    // GitHub /releases/latest payload: tag_name = the version, html_url = the release page.
    const remote = typeof info.tag_name === "string" ? info.tag_name.trim() : "";
    if (!remote || !appVersion || !isNewerVersion(remote, appVersion)) return false;
    const shown = remote.replace(/^v/i, ""); // display without a leading "v"
    updateText.innerHTML = "";
    const strong = document.createElement("strong");
    strong.textContent = "Update available";
    updateText.appendChild(strong);
    updateText.appendChild(document.createTextNode(
      " Version " + shown + " is available (you have " + appVersion + "). "));
    const url = typeof info.html_url === "string" ? info.html_url : "";
    if (url && /^https?:\/\//i.test(url)) {
      const a = document.createElement("a");
      a.href = url; a.target = "_blank"; a.rel = "noopener noreferrer";
      a.textContent = "View release ↗";
      updateText.appendChild(a);
    }
    updateBanner.hidden = false;
    return true;
  }
  function loadUpdate() {
    return fetchThrottledCached(UPDATE_SOURCE_URL, UPDATE_LASTFETCH_KEY, UPDATE_CACHE_KEY, renderUpdate);
  }

  // ── auto-update: a downloaded, verified update waits for Visual Studio to close ──
  // Replaces the plain "Update available" banner (the host only stages with auto-update on).
  function updateStaged(m) {
    if (!updateBanner || !updateText || !m) return;
    if (!m.version) { // the release was withdrawn → nothing gets installed any more
      if (stagedUpdateVersion) updateBanner.hidden = true;
      stagedUpdateVersion = "";
      return;
    }
    stagedUpdateVersion = m.version;
    updateText.innerHTML = "";
    const strong = document.createElement("strong");
    strong.textContent = "Update ready";
    updateText.appendChild(strong);
    updateText.appendChild(document.createTextNode(
      " Version " + m.version + " is downloaded and installs when you close " + hostName + ". "));
    const restart = el("button", "notice-action", "Restart now");
    restart.title = "Close " + hostName + ", install the update and start it again"
      + (hasEditor ? " (you are asked about unsaved files as usual)" : "");
    restart.addEventListener("click", () => {
      restart.disabled = true;
      restart.textContent = "Closing " + hostName + "…";
      post("update.restart");
    });
    // Link first, then the action — "Restart now" closes the program, so it comes last.
    if (m.url && /^https?:\/\//i.test(m.url)) {
      const a = document.createElement("a");
      a.href = m.url; a.target = "_blank"; a.rel = "noopener noreferrer";
      a.textContent = "What's new ↗";
      updateText.appendChild(a);
      updateText.appendChild(document.createTextNode(" "));
    }
    updateText.appendChild(restart);
    updateBanner.hidden = false;
  }

  // ── manual "Check now" (settings window → host → check.run) ──────────────
  // Fetches right away, past the 1 h throttle (the click is the consent for this one request),
  // refreshes the cache + banner, and reports a human-readable line back for the settings window.
  async function runManualCheck(kind) {
    const isNotice = kind === "notice";
    if (!isNotice && kind !== "update") return;
    const fetched = await fetchJsonQuietly(isNotice ? NOTICE_SOURCE_URL : UPDATE_SOURCE_URL);
    lsWriteTs(isNotice ? NOTICE_LASTFETCH_KEY : UPDATE_LASTFETCH_KEY, Date.now());
    if (!fetched) {
      post("check.result", { kind, ok: false, message: "Could not reach GitHub (offline or blocked) — try again later." });
      return;
    }
    lsWriteJson(isNotice ? NOTICE_CACHE_KEY : UPDATE_CACHE_KEY, fetched);

    let message;
    if (isNotice) {
      const shown = renderNotice(fetched);
      const notice = noticeForHost(fetched);
      const title = notice && typeof notice.title === "string" ? notice.title.trim() : "";
      message = shown
        ? "Announcement found" + (title ? ": “" + title + "”" : "") + " — shown at the top of the chat."
        : "No current announcement.";
    } else {
      const remote = typeof fetched.tag_name === "string" ? fetched.tag_name.trim().replace(/^v/i, "") : "";
      const shown = renderUpdate(fetched);
      if (!remote) message = "No published release found.";
      else if (stagedUpdateVersion && stagedUpdateVersion === remote)
        message = "Version " + remote + " is downloaded — it installs when you close " + hostName + ".";
      else if (shown) message = "Version " + remote + " is available (you have " + appVersion + ") — shown at the top of the chat.";
      else message = "Up to date — the latest release is " + remote + (appVersion ? ", you have " + appVersion : "") + ".";
    }
    post("check.result", { kind, ok: true, message });
  }

  // ── consent + evaluation ───────────────────────────────────────────────────
  // Decide what to do once we know the persisted opt-in state (from session.init / banner.settings).
  // Shows the one-time consent popup (asks about BOTH announcements and updates), or fetches the
  // banners that are already allowed. Runs at most once per window load.
  function evaluateBanners(s) {
    if (bannersEvaluated) return;
    bannersEvaluated = true;
    appVersion = s.appVersion || appVersion;
    // The same popup also carries the checkpoint and model-list opt-ins, so an undecided one of those
    // opens it as well (an existing install therefore sees the dialog once more after an update that
    // introduces a new opt-in).
    if (!s.noticeDecided || !s.updateDecided || !s.checkpointsDecided || !s.modelsDecided || !s.autoUpdateDecided) {
      openConsentPopup(s);
      return;
    }
    if (s.noticeEnabled) loadNotice();
    if (s.updateEnabled) loadUpdate();
  }

  // First-run consent popup — announcements, update notifications AND file checkpoints in one dialog.
  function openConsentPopup(s) {
    if (!overlayLayer) return;
    const backdrop = el("div", "modal-backdrop");
    const modal = el("div", "modal");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", "Getting started");
    modal.appendChild(el("div", "modal-title", "Getting started"));

    const body = el("div", "modal-body");
    body.textContent =
      "Choose what Code Astrogator should do for you. All but the last one use the project's GitHub "
      + "(a small network request); the last one is local only. All of them can be changed anytime in "
      + "the settings.";
    modal.appendChild(body);

    // Pre-fill: reflect a previously-decided choice, otherwise suggest "on".
    const ann = consentRow("Show announcements from the project",
      s.noticeDecided ? !!s.noticeEnabled : true);
    const upd = consentRow("Notify me about new versions (updates)",
      s.updateDecided ? !!s.updateEnabled : true);
    // Model list: fetched host-side (at most every 12 h) so a newly released Claude model shows up in
    // the picker without an extension update. Off ⇒ the list shipped with this version is used.
    const mdl = consentRow(
      "Keep the list of selectable Claude models up to date from the project's GitHub",
      s.modelsDecided ? !!s.modelsEnabled : true);
    // Auto-update is on by default (pre-ticked); the host only acts on it once this popup was answered.
    const aup = consentRow(
      "Install updates automatically when " + hostName + " closes (downloads the release from the project's GitHub)",
      s.autoUpdateDecided ? !!s.autoUpdateEnabled : true);
    modal.appendChild(ann.row);
    modal.appendChild(upd.row);
    modal.appendChild(aup.row);
    modal.appendChild(mdl.row);

    // Checkpoints: needs git, so the row is disabled (and forced off) when the host reports none.
    const cpAvailable = !!s.checkpointsGitAvailable;
    const cp = consentRow(
      "Create a file checkpoint before each prompt, so any message can be rewound from its hover "
      + "menu (local only, no network; kept for " + (s.checkpointsRetentionDays || 30) + " days)",
      cpAvailable && (s.checkpointsDecided ? !!s.checkpointsEnabled : true));
    if (!cpAvailable) {
      cp.input.checked = false;
      cp.input.disabled = true;
      cp.row.title = "Git was not found on PATH — checkpoints are unavailable.";
      cp.row.classList.add("consent-row-off");
    }
    modal.appendChild(cp.row);

    const actions = el("div", "modal-actions");
    const save = el("button", "modal-btn primary", "Save");
    save.addEventListener("click", () => {
      const noticeEnabled = ann.input.checked, updateEnabled = upd.input.checked;
      const checkpointsEnabled = cp.input.checked;
      post("consent.set", {
        noticeEnabled: noticeEnabled,
        updateEnabled: updateEnabled,
        modelsEnabled: mdl.input.checked,
        autoUpdateEnabled: aup.input.checked,
        checkpointsEnabled: checkpointsEnabled,
      });
      state.checkpoints.enabled = checkpointsEnabled;
      state.checkpoints.decided = true;
      if (backdrop.parentNode) backdrop.parentNode.removeChild(backdrop);
      if (noticeEnabled) loadNotice();
      if (updateEnabled) loadUpdate();
      showPendingWhatsNew(); // a "What's new" that arrived while this popup was open
    });
    actions.appendChild(save);
    modal.appendChild(actions);

    backdrop.appendChild(modal);
    overlayLayer.appendChild(backdrop);
    save.focus();
  }

  // ── "What's new" — the first start on a new version (host: whatsnew.show, sections of the shipped CHANGELOG.md) ──
  let pendingWhatsNew = null;

  function onWhatsNew(m) {
    if (!m || !(m.entries || []).length) return;
    pendingWhatsNew = m;
    // the first-run consent popup goes first; its Save shows this right after
    if (overlayLayer && overlayLayer.querySelector('[aria-label="Getting started"]')) return;
    showPendingWhatsNew();
  }

  function showPendingWhatsNew() {
    const m = pendingWhatsNew;
    if (!m || !overlayLayer) return;
    pendingWhatsNew = null;
    closeAllOverlays();
    const backdrop = el("div", "modal-backdrop");
    const modal = el("div", "modal whatsnew");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", "What's new");
    modal.appendChild(el("div", "modal-title", "What's new in Code Astrogator " + (m.version || "")));
    const body = el("div", "whatsnew-body md");
    m.entries.forEach((e) => {
      body.appendChild(el("div", "whatsnew-version", e.version + (e.date ? " · " + e.date : "")));
      body.appendChild(renderMarkdown(e.markdown || "", { refs: false }));
    });
    modal.appendChild(body);
    const actions = el("div", "modal-actions");
    const full = el("button", "modal-btn", "Full changelog ↗");
    full.addEventListener("click", () => window.open("https://github.com/finex7070/CodeAstrogator/blob/main/CHANGELOG.md", "_blank", "noopener"));
    const close = el("button", "modal-btn primary", "Got it");
    close.addEventListener("click", closeModal);
    actions.appendChild(full);
    actions.appendChild(close);
    modal.appendChild(actions);
    backdrop.appendChild(modal);
    backdrop.addEventListener("mousedown", (ev) => { if (ev.target === backdrop) closeModal(); });
    overlayLayer.appendChild(backdrop);
    openModalEl = backdrop;
    close.focus();
    post("whatsnew.seen", { version: m.version }); // shown = seen; it does not come back on the next start
  }

  // A labelled checkbox row for the consent popup; returns { row, input }.
  function consentRow(label, checked) {
    const row = el("label", "consent-row");
    const input = document.createElement("input");
    input.type = "checkbox";
    input.checked = !!checked;
    row.appendChild(input);
    row.appendChild(el("span", "consent-label", label));
    return { row: row, input: input };
  }

  // Live update pushed by the host when a banner setting changes in the settings window.
  function applyBannerSettings(m) {
    bannersEvaluated = true; // explicit settings exist now → never auto-show the consent popup
    if (m.appVersion) appVersion = m.appVersion;
    if (m.noticeEnabled) loadNotice();
    else if (noticeBanner) noticeBanner.hidden = true;
    if (m.updateEnabled) loadUpdate();
    else if (updateBanner) updateBanner.hidden = true;
  }

  // -------------------------------------------------------------------------
  // Host bridge (§3) — postMessage out, addEventListener in
  // -------------------------------------------------------------------------
  const hasHost = !!(window.chrome && window.chrome.webview);

  function post(type, payload) {
    const msg = Object.assign({ type }, payload || {});
    if (msg.tab === undefined && T && !isPanelMessage(type)) msg.tab = T.id;
    if (hasHost) {
      window.chrome.webview.postMessage(msg);
    } else if (mock) {
      mock.receive(msg);
    }
  }

  function onHostMessage(data) {
    let m = data;
    if (typeof m === "string") {
      try { m = JSON.parse(m); } catch (e) { return; }
    }
    if (!m || !m.type) return;
    handle(m);
  }

  if (hasHost) {
    window.chrome.webview.addEventListener("message", (e) => onHostMessage(e.data));
  }

  // -------------------------------------------------------------------------
  // host → web dispatcher (§3.1)
  // -------------------------------------------------------------------------
  function handle(m) {
    // a session message belongs to its tab (the host announces new tabs with tabs.state first).
    // manage.* messages use `tab` for the plugins panel's own tabs — never a chat tab.
    const chatTab = isPanelMessage(m.type) ? null : m.tab;
    const tab = chatTab ? tabById(chatTab) : activeTab;
    if (!tab) return; // a late message of a tab that was closed meanwhile
    return inTab(tab, () => handleInTab(m));
  }

  /** The plugins panel's messages carry `tab` = the panel tab ("installed", …), not a chat tab. */
  function isPanelMessage(type) { return String(type || "").indexOf("manage.") === 0; }

  function handleInTab(m) {
    switch (m.type) {
      case "theme": return applyTheme(m);
      case "auth.state": return applyAuth(m);
      case "auth.login": return onAuthLogin(m);
      case "auth.required": return onAuthRequired(m);
      case "session.init": return applySessionInit(m);
      case "session.id": state.sessionId = m.sessionId; return renderTabStrip(); // a new chat got its CLI session
      case "session.title": state.title = m.title || state.title; return updateTitle();
      case "tabs.state": return applyTabsState(m);
      case "session.list": return onChatList("history", m.sessions || [], m.archived || 0);
      case "archive.list": return onChatList("archive", m.sessions || [], 0);
      case "transcript.load": return loadTranscript(m);
      case "transcript.mirror": return applyTranscriptMirror(m);
      case "remote.prompt": return onRemotePrompt(m);
      case "status": return applyStatus(m.state, m.text, m.detail);
      case "font.state": return applyFontState(m);
      case "appearance.state": return applyAppearance(m);
      case "assistant.start": return assistantStart(m.id);
      case "assistant.delta": return assistantDelta(m.id, m.text);
      case "assistant.end": return assistantEnd(m.id);
      case "tool.use": return toolUse(m);
      case "tool.result": return toolResult(m);
      case "tool.output": return toolOutput(m);
      case "tool.stopFailed": return toolStopFailed(m);
      case "background.tasks": return renderBackgroundTasks(m.tasks || []);
      case "permission.request": return permissionRequest(m);
      case "permission.result": return applyPermissionResult(m);
      case "permission.finalize": return finalizePermissionCard(m.requestId, m.status);
      case "permission.expire": return expirePermissionCard(m.requestId);
      case "editReview.turnList": return applyTurnReviewList(m.files || []);
      case "editReview.turnFileDone": return turnReviewFileDone(m.path);
      case "editReview.turnFileState": return turnReviewFileState(m.path, m.allDecided);
      case "editReview.turnListClear": return clearTurnReview();
      case "mode.update": return applyModeUpdate(m);
      case "models.list": return applyModelCatalog(m.models || []);
      case "question.request": return questionRequest(m);
      case "chat.elsewhere":
        T.elsewhere = !!m.on;
        if (T.elsewhere) setPromptSuggestion(""); // it predicted the prompt that is being answered there
        updateSendEnabled();
        return;
      case "turn.result": return turnResult(m);
      case "agent.result": return agentResult(m);
      case "usage.update": return usageUpdate(m);
      case "system.note": return systemNote(m);
      case "thinking.start": return thinkingStart(m.id);
      case "thinking.delta": return thinkingDelta(m.id, m.text, m.estimatedTokens);
      case "thinking.end": return thinkingEnd(m.id);
      case "attach.added": return attachAdded(m.attachments || []);
      case "composer.focus": return focusComposer();
      case "autocompact.state": return applyAutoCompactState(m);
      case "attachment.preview": return onAttachmentPreview(m);
      case "files.matches": return onFileMatches(m);
      case "session.matches": return onChatMatches("history", m);
      case "archive.matches": return onChatMatches("archive", m);
      case "files.resolved": return onFilesResolved(m);
      case "slash.commands": return onSlashCommands(m.commands || []);
      case "remote.state": return applyRemoteState(m);
      case "activeFile": return applyActiveFile(m);
      case "folder.state": return applyFolderState(m);
      case "composer.append": return appendToComposer(m.text);
      case "prompt.suggestion": return onPromptSuggestion(m.text);
      case "context.usage": return onContextUsage(m);
      case "banner.settings": return applyBannerSettings(m);
      case "check.run": return runManualCheck(m.kind);
      case "update.staged": return updateStaged(m);
      case "checkpoint.settings": return applyCheckpointSettings(m);
      case "checkpoint.created": return checkpointCreated(m);
      case "checkpoint.expired": return checkpointExpired(m.shas || []);
      case "checkpoint.preview": return checkpointPreview(m);
      case "checkpoint.restored": return checkpointRestored(m);
      case "rewind.note": return appendNode(buildRewindNote(m));
      case "patterns.checked": {
        const pop = document.querySelector(".approve-pop");
        if (pop) pop.dispatchEvent(new CustomEvent("patternschecked", { detail: m.warnings || [] }));
        return;
      }
      case "rewind.undoable": return applyUndoableRewind(m.id);
      case "rewind.undoConfirm": return confirmRewindUndo(m.id, m.files || []);
      case "rewind.undone": return rewindUndone(m.id);
      case "error": return errorMessage(m.message);
      case "notify": return showNotify(m);
      case "whatsnew.show": return onWhatsNew(m);
      case "manage.plugins":
      case "manage.available":
      case "manage.skills":
      case "manage.mcp":
      case "manage.marketplaces":
      case "manage.details":
      case "manage.error":
      case "manage.actionResult":
        return onManageMessage(m);
    }
  }

  /** CLI-reported slash commands (bare names) replace the static fallback list.
      /help stays — it is answered host-side even though the CLI rejects it. */
  function onSlashCommands(names) {
    if (!names.length) return;
    const cmds = names.map((n) => {
      const command = String(n).charAt(0) === "/" ? String(n) : "/" + n;
      return { command, desc: SLASH_DESCRIPTIONS[command] || "" };
    });
    // answered by the panel itself (help text, sign-in dialog) — always offered
    ["/help", "/login", "/logout"].forEach((command) => {
      if (!cmds.some((c) => c.command === command)) cmds.push({ command, desc: SLASH_DESCRIPTIONS[command] });
    });
    SLASH_COMMANDS.length = 0;
    Array.prototype.push.apply(SLASH_COMMANDS, cmds);
  }

  /** Host returns picker results for attach.files / attach.context / attach.browse. */
  function attachAdded(attachments) {
    attachments.forEach((a) =>
      addAttachment(a && (a.name || a.path) ? a.name || a.path : String(a), a && a.path)
    );
  }

  // -------------------------------------------------------------------------
  // Theme (§6/§8)
  // -------------------------------------------------------------------------
  function applyTheme(m) {
    state.themeMode = m.mode || state.themeMode;
    state.resolvedTheme = m.resolved || (m.mode === "light" ? "light" : "dark");
    const docEl = document.documentElement;
    docEl.classList.add("themed-transition");
    docEl.setAttribute("data-theme", state.resolvedTheme);
    // Replace the inline var overrides on :root. We must clear the ones set by a
    // previous theme message first — switching from "auto" (which ships VS-theme
    // vars like --bg) to an explicit dark/light mode (which ships empty vars and
    // relies on the data-theme palette) would otherwise leave stale backgrounds
    // behind, so only the palette-only colors change.
    const prevKeys = state.appliedThemeVars || [];
    for (let i = 0; i < prevKeys.length; i++) docEl.style.removeProperty(prevKeys[i]);
    const nextKeys = [];
    if (m.vars && typeof m.vars === "object") {
      for (const k in m.vars) {
        if (Object.prototype.hasOwnProperty.call(m.vars, k)) {
          docEl.style.setProperty(k, m.vars[k]);
          nextKeys.push(k);
        }
      }
    }
    state.appliedThemeVars = nextKeys;
    if (state.accent) applyAccent(state.accent); // recompute hover shade for the new theme
    if (state.appearance) applyThemeDependentColors(); // syntax tokens + own-message color have dark/light variants
  }

  // ---- Custom brand/accent color ------------------------------------------
  // Applied as inline overrides on :root so they win over both theme palettes.
  // Derived shades (hover/faint + Claude's bubble tint) are computed from the hex.
  // hex === "" reverts to the built-in per-theme accent.
  const ACCENT_KEYS = [
    "--accent", "--accent-hover", "--accent-faint",
    "--msg-assistant-bg", "--msg-assistant-border", "--msg-assistant-fg",
  ];
  function hexToRgb(hex) {
    let h = String(hex || "").trim().replace(/^#/, "");
    if (h.length === 3) h = h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
    if (!/^[0-9a-fA-F]{6}$/.test(h)) return null;
    return { r: parseInt(h.slice(0, 2), 16), g: parseInt(h.slice(2, 4), 16), b: parseInt(h.slice(4, 6), 16) };
  }
  function mixToward(c, target, t) { return Math.round(c + (target - c) * t); }
  function applyAccent(hex) {
    const docEl = document.documentElement;
    const rgb = hexToRgb(hex);
    state.accent = rgb ? "#" + [rgb.r, rgb.g, rgb.b].map((x) => x.toString(16).padStart(2, "0")).join("") : "";
    if (!rgb) { ACCENT_KEYS.forEach((k) => docEl.style.removeProperty(k)); return; }
    // lighten in dark themes, darken slightly in light themes for the hover shade
    const toward = state.resolvedTheme === "light" ? 0 : 255;
    const hover = `rgb(${mixToward(rgb.r, toward, 0.18)},${mixToward(rgb.g, toward, 0.18)},${mixToward(rgb.b, toward, 0.18)})`;
    const rgba = (a) => `rgba(${rgb.r},${rgb.g},${rgb.b},${a})`;
    docEl.style.setProperty("--accent", state.accent);
    docEl.style.setProperty("--accent-hover", hover);
    docEl.style.setProperty("--accent-faint", rgba(0.16));
    docEl.style.setProperty("--msg-assistant-bg", rgba(0.14));
    docEl.style.setProperty("--msg-assistant-border", rgba(0.46));
    docEl.style.setProperty("--msg-assistant-fg", state.accent);
  }

  // ---- appearance.state: syntax theme (gear popover), own-message color, bubble tint, color-blind diffs ----
  // Syntax themes: token colors per panel theme (dark/light). "default" = the accent-based stylesheet colors.
  const SYNTAX_THEMES = {
    default: { label: "Default (accent)" },
    vs: { label: "Visual Studio",
      dark: { kw: "#569cd6", str: "#ce9178", num: "#b5cea8", com: "#6a9955", fn: "#dcdcaa" },
      light: { kw: "#0000ff", str: "#a31515", num: "#098658", com: "#008000", fn: "#795e26" } },
    github: { label: "GitHub",
      dark: { kw: "#ff7b72", str: "#a5d6ff", num: "#79c0ff", com: "#8b949e", fn: "#d2a8ff" },
      light: { kw: "#cf222e", str: "#0a3069", num: "#0550ae", com: "#6e7781", fn: "#8250df" } },
    monokai: { label: "Monokai",
      dark: { kw: "#f92672", str: "#e6db74", num: "#ae81ff", com: "#75715e", fn: "#a6e22e" },
      light: { kw: "#e14775", str: "#cc7a0a", num: "#7058be", com: "#a59f85", fn: "#269d69" } },
    solarized: { label: "Solarized",
      dark: { kw: "#859900", str: "#2aa198", num: "#d33682", com: "#586e75", fn: "#268bd2" },
      light: { kw: "#859900", str: "#2aa198", num: "#d33682", com: "#93a1a1", fn: "#268bd2" } },
  };
  state.appearance = { syntaxTheme: "default", userColor: "", bubbleIntensity: "normal", colorBlindDiffs: false, showTimestamps: false, showStage: true, seasonalEvents: true };

  function applyAppearance(m) {
    state.appearance = {
      syntaxTheme: SYNTAX_THEMES[m.syntaxTheme] ? m.syntaxTheme : "default",
      userColor: m.userColor || "",
      bubbleIntensity: m.bubbleIntensity || "normal",
      colorBlindDiffs: !!m.colorBlindDiffs,
      showTimestamps: !!m.showTimestamps,
      showStage: m.showStage !== false,
      seasonalEvents: m.seasonalEvents !== false,
    };
    const cl = document.documentElement.classList;
    cl.toggle("diffs-cb", state.appearance.colorBlindDiffs);
    stage.show(state.appearance.showStage);
    stage.seasons(state.appearance.seasonalEvents);
    cl.toggle("show-timestamps", state.appearance.showTimestamps); // the .msg-time labels (settings window)
    ["off", "subtle", "strong"].forEach((b) => cl.toggle("bubbles-" + b, state.appearance.bubbleIntensity === b));
    applyThemeDependentColors();
  }

  // Both depend on dark/light → re-run from applyTheme too.
  function applyThemeDependentColors() {
    const rs = document.documentElement.style;
    const light = state.resolvedTheme === "light";
    const theme = SYNTAX_THEMES[state.appearance.syntaxTheme];
    const tokens = theme && (light ? theme.light : theme.dark);
    ["kw", "str", "num", "com", "fn"].forEach((k) =>
      tokens ? rs.setProperty("--tok-" + k, tokens[k]) : rs.removeProperty("--tok-" + k));
    const rgb = hexToRgb(state.appearance.userColor);
    if (rgb) {
      const rgba = (a) => `rgba(${rgb.r},${rgb.g},${rgb.b},${a})`;
      rs.setProperty("--msg-user-bg", rgba(light ? 0.10 : 0.14));
      rs.setProperty("--msg-user-border", rgba(light ? 0.38 : 0.45));
      rs.setProperty("--msg-user-fg", state.appearance.userColor);
    } else {
      ["--msg-user-bg", "--msg-user-border", "--msg-user-fg"].forEach((k) => rs.removeProperty(k));
    }
  }

  // Gear popover → Syntax theme (under the accent color)
  function buildSyntaxPicker() {
    const select = document.createElement("select");
    select.className = "font-select syntax-select";
    Object.keys(SYNTAX_THEMES).forEach((key) => {
      const o = document.createElement("option");
      o.value = key;
      o.textContent = SYNTAX_THEMES[key].label;
      select.appendChild(o);
    });
    select.value = state.appearance.syntaxTheme;
    select.title = "Colors of code blocks (each theme has a dark and a light variant)";
    select.addEventListener("change", () => {
      state.appearance.syntaxTheme = select.value;
      applyThemeDependentColors();
      post("syntax.set", { theme: select.value });
    });
    return select;
  }

  function applyAuth(m) {
    const was = state.loggedIn;
    state.loggedIn = !!m.loggedIn;
    state.authMode = m.mode || "none";
    state.account = m;
    // every tab that shows only the welcome / sign-in view switches between the two (never a conversation)
    if (was !== state.loggedIn || !isTabEmpty(T)) {
      tabs.forEach((tab) => inTab(tab, () => { if (isTabEmpty(tab)) renderEmptyOrSignin(); }));
    } else {
      renderEmptyOrSignin();
    }
    // signed in again → the "Sign in again" cards are done
    if (state.loggedIn) document.querySelectorAll(".auth-card:not(.done)").forEach((c) => {
      c.classList.add("done");
      const b = c.querySelector(".auth-card-btn");
      if (b) { b.disabled = true; b.textContent = "Signed in ✓"; }
    });
  }

  /** True when the tab's transcript shows nothing but the welcome / sign-in view. */
  function isTabEmpty(tab) {
    return Array.prototype.every.call(tab.inner.children,
      (c) => c.classList.contains("empty-state") || c.classList.contains("signin-state"));
  }

  function applySessionInit(m) {
    T.mirrorNodes = null;
    setPromptSuggestion(""); // belongs to the conversation being left
    state.sessionId = m.sessionId;
    state.title = m.title || "Untitled";
    state.model = m.model || state.model;
    state.effort = m.effort || state.effort;
    state.planMode = !!m.planMode;
    state.ultracode = !!m.ultracode;
    state.verbosity = m.verbosity || state.verbosity;
    applyVerbosity();
    if (m.accent !== undefined) applyAccent(m.accent); // sticky custom brand color
    state.permissionMode = m.permissionMode || state.permissionMode;
    if (m.autoAcceptCommands !== undefined) state.autoAcceptCommands = !!m.autoAcceptCommands;
    if (m.reviewEditsInEditor !== undefined) state.reviewEditsInEditor = !!m.reviewEditsInEditor;
    if (m.reviewEditsAtTurnEnd !== undefined) state.reviewEditsAtTurnEnd = !!m.reviewEditsAtTurnEnd;
    if (m.hostName) hostName = m.hostName;
    if (m.hasEditor !== undefined) hasEditor = !!m.hasEditor;
    T.elsewhere = !!m.elsewhere;
    clearTurnReview(); // fresh session view → drop any pending changed-files review (host re-posts on reload)
    state.cwd = m.cwd || "";
    state.tokens = m.tokens || 0;
    state.contextTokens = m.contextTokens || 0;
    state.contextWindow = m.contextWindow || 0;
    state.contextUsage = m.contextUsage || null;
    state.limits = m.limits || { sessionPct: 0, weeklyPct: 0 };
    state.plan = m.plan || "";
    state.messages = [];
    state.activeAssistant = null;
    state.pendingPermissions.clear(); // fresh view — drop any stale open-card ids
    resetTasks(); // new session → clear the tasks banner
    if (m.checkpoints) state.checkpoints = m.checkpoints;
    refreshRewindButtons();
    state.expiredCheckpoints.clear();
    T.lastUserRow = null;
    T.inner.innerHTML = "";
    T.curTurnDivider = null; T.curTurnFooter = null; T.footerChain = null; // transcript cleared → drop stale turn-footer refs
    clearRunningAgents(); // transcript cleared → drop any running-agents list
    if (m.transcriptFollows) T.inner.appendChild(el("div", "transcript-follows", "Loading the chat…")); // comes when it is selected
    else renderEmptyOrSignin();
    updateTitle();
    updateModelModeLabel();
    updateStatusbar();
    applyStatus("ready");
    // First session.init carries the persisted opt-in state + installed version → consent popup
    // (asks about announcements AND updates) or fetch the allowed banners (once per window load).
    evaluateBanners({
      noticeEnabled: !!m.noticeFetchEnabled,
      noticeDecided: !!m.noticeFetchDecided,
      updateEnabled: !!m.updateCheckEnabled,
      updateDecided: !!m.updateCheckDecided,
      modelsEnabled: !!m.modelCatalogFetchEnabled,
      modelsDecided: !!m.modelCatalogFetchDecided,
      autoUpdateEnabled: !!m.autoUpdateEnabled,
      autoUpdateDecided: !!m.autoUpdateDecided,
      checkpointsEnabled: !!state.checkpoints.enabled,
      checkpointsDecided: !!state.checkpoints.decided,
      checkpointsGitAvailable: !!state.checkpoints.gitAvailable,
      checkpointsRetentionDays: state.checkpoints.retentionDays,
      appVersion: m.appVersion || "",
    });
  }

  function loadTranscript(m) {
    T.mirrorNodes = null; // a full load replaces whatever the live mirror drew
    // a stored next-prompt suggestion of this chat comes back (VS restart, solution reload, history switch)
    setPromptSuggestion(m.promptSuggestion && !state.remoteActive && !isTurnActive() && !T.elsewhere ? m.promptSuggestion : "");
    state.sessionId = m.sessionId;
    state.title = m.title || state.title;
    state.messages = [];
    state.activeAssistant = null;
    state.pendingPermissions.clear(); // fresh view — drop any stale open-card ids
    resetTasks(); // rebuilt below from the loaded tool messages
    state.expiredCheckpoints.clear(); // host re-reports pruned snapshots after this load
    T.lastUserRow = null;
    T.inner.innerHTML = "";
    T.curTurnDivider = null; T.curTurnFooter = null; T.footerChain = null; // transcript cleared → drop stale turn-footer refs
    clearRunningAgents(); // transcript cleared → drop any running-agents list
    updateTitle();
    const msgs = m.messages || [];
    if (msgs.length === 0) {
      renderEmptyOrSignin();
    } else {
      msgs.forEach(renderHistoricMessage);
      collapseRewoundRuns(true); // discarded turns the conversation already moved past
    }
    scrollToBottom(true);
  }

  /**
   * host→web transcript.mirror { reset, from, messages }: the live mirror of a Remote Control session. `reset` rebuilds
   * the view from the remote transcript; otherwise only message `from` onwards is redrawn (normally the newest one, or a
   * tool card whose result arrived) — no flicker, and the scroll position stays unless you were at the bottom.
   */
  function applyTranscriptMirror(m) {
    const msgs = m.messages || [];
    const atBottom = isNearBottom();
    if (m.reset || !T.mirrorNodes) {
      T.mirrorNodes = [];
      T.inner.innerHTML = "";
      T.lastUserRow = null;
      T.curTurnDivider = null; T.curTurnFooter = null; T.footerChain = null;
      if (m.title) { state.title = m.title; updateTitle(); }
    } else {
      const from = Math.max(0, Math.min(m.from || 0, T.mirrorNodes.length));
      for (let i = T.mirrorNodes.length - 1; i >= from; i--) T.mirrorNodes[i].forEach((n) => n.remove());
      T.mirrorNodes.length = from;
    }
    msgs.forEach((msg) => {
      const before = T.inner.lastChild;
      renderHistoricMessage(msg);
      const nodes = [];
      for (let n = before ? before.nextSibling : T.inner.firstChild; n; n = n.nextSibling) nodes.push(n);
      T.mirrorNodes.push(nodes);
    });
    if (!T.inner.firstChild) renderEmptyOrSignin();
    if (atBottom) scrollToBottom(true);
    else updateJumpPill();
  }

  // -------------------------------------------------------------------------
  // File checkpoints / rewind
  // A snapshot is taken host-side before each prompt and at the end of each turn. Hovering a user
  // message reveals a rewind button; its menu offers the same three scopes as the Claude desktop
  // app (code / conversation / both), with a diff preview and per-file selection first.
  // -------------------------------------------------------------------------
  let cpPreview = null;     // open rewind modal: {sha, scope, backdrop, listEl, files, selected}

  function applyCheckpointSettings(m) {
    state.checkpoints = {
      enabled: !!m.enabled,
      gitAvailable: !!m.gitAvailable,
      decided: m.decided !== undefined ? !!m.decided : state.checkpoints.decided,
      retentionDays: m.retentionDays !== undefined ? m.retentionDays : state.checkpoints.retentionDays,
    };
    refreshRewindButtons();
  }

  /** Turning checkpoints off hides every rewind button; existing snapshots stay usable when back on. */
  function refreshRewindButtons() {
    root.classList.toggle("no-checkpoints", !state.checkpoints.enabled);
  }

  /** Adds (or updates) the hover rewind button on a user bubble. */
  function attachRewindButton(row, sha) {
    if (!row || !sha) return;
    row.dataset.checkpoint = sha;
    const bubble = row.querySelector(".msg-body");
    if (!bubble || bubble.querySelector(".msg-rewind-btn")) {
      markExpiredRewind(row);
      return;
    }
    const btn = el("button", "msg-rewind-btn");
    btn.type = "button";
    btn.title = "Rewind to here";
    btn.setAttribute("aria-label", "Rewind to this message");
    btn.appendChild(iconRewind());
    btn.addEventListener("click", (e) => {
      e.stopPropagation();
      if (btn.disabled) return;
      openRewindModal(sha, row);
    });
    bubble.appendChild(btn);
    markExpiredRewind(row);
  }

  function markExpiredRewind(row) {
    const sha = row && row.dataset ? row.dataset.checkpoint : "";
    if (!sha || !state.expiredCheckpoints.has(sha)) return;
    const btn = row.querySelector(".msg-rewind-btn");
    if (!btn) return;
    btn.disabled = true;
    btn.classList.add("expired");
    btn.title = "Checkpoint expired (retention: "
      + (state.checkpoints.retentionDays ? state.checkpoints.retentionDays + " days" : "off") + ")";
  }

  function checkpointCreated(m) {
    if (!m.sha || !T.lastUserRow) return;
    if (m.messageId) T.lastUserRow.dataset.msgId = m.messageId;
    attachRewindButton(T.lastUserRow, m.sha);
  }

  function checkpointExpired(shas) {
    shas.forEach((s) => state.expiredCheckpoints.add(s));
    Array.prototype.forEach.call(
      T.inner.querySelectorAll(".msg-user[data-checkpoint]"), markExpiredRewind);
  }

  /** Rewind dialog: asks the host what a rewind would change, then offers the three scopes. */
  function openRewindModal(sha, row) {
    closeAllOverlays();
    const backdrop = el("div", "modal-backdrop");
    const modal = el("div", "modal cp-modal");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", "Rewind to this point");
    modal.appendChild(el("div", "modal-title", "Rewind to this point"));
    const body = el("div", "modal-body", "Checking what changed since this message…");
    modal.appendChild(body);
    if (tabs.some((x) => x !== activeTab && x.hasWorked)) {
      // the checkpoints cover the whole workspace — the other chats' edits are in them too
      modal.appendChild(el("div", "cp-tabs-hint",
        "Other chats have worked in this workspace, too — rewinding files can also undo changes made there."));
    }
    const list = el("div", "cp-files");
    modal.appendChild(list);
    const actions = el("div", "modal-actions cp-actions");
    modal.appendChild(actions);

    backdrop.appendChild(modal);
    backdrop.addEventListener("mousedown", (e) => { if (e.target === backdrop) closeModal(); });
    modal.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); closeModal(); } });
    overlayLayer.appendChild(backdrop);
    openModalEl = backdrop;

    cpPreview = {
      sha: sha, scope: "turns", row: row, backdrop: backdrop,
      bodyEl: body, listEl: list, actionsEl: actions, files: [], selected: null, loading: true,
    };
    post("checkpoint.previewRequest", { sha: sha, scope: "turns" });
  }

  function checkpointPreview(m) {
    if (!cpPreview || cpPreview.sha !== m.sha) return;
    if (!cpPreview.backdrop.parentNode) { cpPreview = null; return; } // dialog was closed meanwhile
    if (m.scope && m.scope !== cpPreview.scope) return; // answer to the scope that was shown before the switch
    cpPreview.files = m.files || [];
    cpPreview.loading = false;
    cpPreview.selected = new Set(); // nothing preselected — "Rewind all" doesn't need the ticks
    renderRewindModal(m);
  }

  function renderRewindModal(m) {
    const p = cpPreview;
    const files = p.files;
    const showingAll = p.scope === "all";
    p.bodyEl.innerHTML = "";
    p.bodyEl.appendChild(el("div", null, files.length === 0
      ? (showingAll
        ? "Nothing in the workspace differs from this checkpoint."
        : "Claude changed no files after this message.")
      : (showingAll
        ? "Every workspace file that differs from this checkpoint — including your own manual edits."
        : "Files Claude changed in the turns after this message (bash commands and scripts included).")));
    if (m && m.postMissing) {
      p.bodyEl.appendChild(el("div", "cp-warn",
        "A turn ended unexpectedly, so this list can also contain edits you made yourself."));
    }
    if (m && m.truncated) {
      p.bodyEl.appendChild(el("div", "cp-warn", "Only the first 400 files are listed."));
    }

    // File list with per-file checkboxes (all preselected).
    p.listEl.innerHTML = "";
    files.forEach((f) => {
      const rowEl = el("div", "cp-file");
      const cb = document.createElement("input");
      cb.type = "checkbox";
      cb.checked = p.selected.has(f.path);
      function sync() {
        if (cb.checked) p.selected.add(f.path);
        else p.selected.delete(f.path);
        updateRewindActions();
      }
      cb.addEventListener("click", (e) => e.stopPropagation());
      cb.addEventListener("change", sync);
      // Clicking anywhere in the row toggles it (the "open in VS" button stops propagation itself).
      rowEl.addEventListener("click", () => { cb.checked = !cb.checked; sync(); });
      rowEl.appendChild(cb);
      const nameEl = el("span", "cp-file-name", f.path);
      nameEl.title = f.path;
      rowEl.appendChild(nameEl);
      rowEl.appendChild(el("span", "cp-file-status", f.status === "A" ? "new" : f.status === "D" ? "deleted" : ""));
      if (f.binary) {
        rowEl.appendChild(el("span", "cp-file-bin", "binary"));
      } else {
        rowEl.appendChild(el("span", "cp-file-add", "+" + (f.added || 0)));
        rowEl.appendChild(el("span", "cp-file-del", "−" + (f.removed || 0)));
      }
      const openBtn = openFileButton(joinCwd(f.path));
      if (openBtn) rowEl.appendChild(openBtn);
      p.listEl.appendChild(rowEl);
    });

    // Scope switch: the default list is what Claude touched; "all" also covers manual edits.
    const scopeRow = el("label", "consent-row cp-scope");
    const scopeInput = document.createElement("input");
    scopeInput.type = "checkbox";
    scopeInput.checked = showingAll;
    scopeInput.addEventListener("change", () => {
      p.scope = scopeInput.checked ? "all" : "turns";
      // the old scope's list is gone until the new one arrives — nothing to rewind in between
      p.files = [];
      p.selected = new Set();
      p.loading = true;
      updateRewindActions();
      p.bodyEl.textContent = "Checking…";
      p.listEl.innerHTML = "";
      post("checkpoint.previewRequest", { sha: p.sha, scope: p.scope });
    });
    scopeRow.appendChild(scopeInput);
    scopeRow.appendChild(el("span", "consent-label", "Include all workspace changes"));
    p.listEl.appendChild(scopeRow);

    // Three actions: close, files-only (chat untouched), or everything incl. the conversation.
    p.actionsEl.innerHTML = "";
    const cancel = el("button", "modal-btn", "Cancel");
    cancel.addEventListener("click", closeModal);
    p.actionsEl.appendChild(cancel);

    const selBtn = el("button", "modal-btn", "Rewind selected");
    selBtn.addEventListener("click", () => sendRewind("code"));
    p.actionsEl.appendChild(selBtn);
    p.selectedButton = selBtn;
    updateRewindActions();

    const allBtn = el("button", "modal-btn primary", "Rewind all");
    allBtn.title = files.length === 0
      ? "Rewind the conversation to this message (there are no file changes to undo)."
      : "Restore every file listed above and rewind the conversation to this message.";
    allBtn.addEventListener("click", () => sendRewind("both"));
    p.allButton = allBtn;
    p.actionsEl.appendChild(allBtn);
    allBtn.focus();
  }

  /** "Rewind selected" needs at least one ticked file — everything else stays available. */
  function updateRewindActions() {
    const p = cpPreview;
    if (!p || !p.selectedButton) return;
    if (p.allButton) p.allButton.disabled = p.loading;
    const none = !p.selected || p.selected.size === 0;
    p.selectedButton.disabled = none; // (also while loading — nothing is ticked then)
    p.selectedButton.title = none
      ? (p.files.length === 0 ? "There are no file changes to undo." : "Tick at least one file.")
      : "Restore only the ticked files. The conversation stays exactly as it is.";
  }

  /**
   * mode "code" = only the ticked files, conversation untouched.
   * mode "both" = every file the preview lists (so the "include all workspace changes" switch
   * decides how wide that is) plus the conversation.
   */
  function sendRewind(mode) {
    const p = cpPreview;
    if (!p || p.loading) return;
    const paths = mode === "both"
      ? p.files.map((f) => f.path)
      : (p.selected ? Array.from(p.selected) : []);
    post("checkpoint.restore", {
      sha: p.sha,
      scope: mode,
      paths: paths,
      // With the wider scope every difference is meant, so the host can skip the path filter.
      allFiles: mode === "both" && p.scope === "all" && paths.length > 0,
    });
    closeModal();
  }

  function checkpointRestored(m) {
    if (!m.ok) return; // the host already showed the failure as a banner
    if (m.scope === "both" || m.scope === "conversation") applyConversationRewind(m.sha, m.noteId);
  }

  /**
   * Greys out the rewound turn and everything after it, and puts its prompt back into the composer.
   * The checkpoint on a message is the state BEFORE that turn ran, so the message itself counts as
   * discarded too — that is why its prompt goes back into the composer to be re-sent.
   */
  function applyConversationRewind(sha, noteId) {
    // Flatten any existing collapse first, so rewinding to a message inside one behaves the same as
    // rewinding to a top-level one; the runs are re-wrapped with the next prompt.
    unwrapRewoundGroups();
    const target = T.inner.querySelector('.msg-user[data-checkpoint="' + sha + '"]');
    if (!target) return;
    let seen = false;
    Array.prototype.forEach.call(T.inner.children, (node) => {
      if (node === target) seen = true;
      if (!seen || node.classList.contains("rewound")) return;
      node.classList.add("rewound");
      if (noteId) node.dataset.rewoundBy = noteId; // what an undo brings back
    });
    if (!target.previousSibling || !target.previousSibling.classList
      || !target.previousSibling.classList.contains("cp-rewind-marker")) {
      const marker = el("div", "cp-rewind-marker", "Rewound to here — the turns below are discarded");
      if (noteId) marker.dataset.rewoundBy = noteId;
      T.inner.insertBefore(marker, target);
    }
    const prompt = target.dataset.prompt || "";
    T.rewoundPrompt = prompt;
    if (prompt && !isActiveTab()) {
      // the user switched tabs meanwhile — the prompt waits in that tab's composer
      T.composer = { text: prompt, selStart: prompt.length, selEnd: prompt.length };
    } else if (prompt) {
      input.value = prompt;
      autoGrow();
      updateSendEnabled();
      input.focus();
    }
  }

  /**
   * Folds each run of discarded (rewound) messages into one collapsed block. Called when the next
   * prompt is sent — right after the rewind the block stays open so you can see what was dropped,
   * and once the conversation moves on it gets out of the way. `onlyIfFollowed` (transcript load)
   * leaves a run that nothing follows expanded, so a reload right after a rewind looks the same.
   */
  function collapseRewoundRuns(onlyIfFollowed) {
    const nodes = Array.prototype.slice.call(T.inner.children);
    let i = 0;
    while (i < nodes.length) {
      const node = nodes[i];
      if (!node.classList || !node.classList.contains("rewound")
        || node.classList.contains("rewound-group")) {
        i++;
        continue;
      }
      const run = [];
      while (i < nodes.length && nodes[i].classList && nodes[i].classList.contains("rewound")) {
        run.push(nodes[i]);
        i++;
      }
      if (onlyIfFollowed && i >= nodes.length)
        break; // nothing after this run yet → keep it open
      wrapRewoundRun(run);
    }
  }

  /** Moves every collapsed run's nodes back to the top level and drops the wrappers. */
  function unwrapRewoundGroups() {
    Array.prototype.forEach.call(T.inner.querySelectorAll(".rewound-group"), (group) => {
      const body = group.querySelector(".rewound-body");
      if (body) {
        while (body.firstChild) T.inner.insertBefore(body.firstChild, group);
      }
      if (group.parentNode) group.parentNode.removeChild(group);
    });
  }

  function wrapRewoundRun(run) {
    if (!run.length) return;
    const first = run[0];
    // The "Rewound to here" marker directly above the run becomes the collapse header.
    const marker = first.previousSibling;
    const group = el("div", "rewound-group collapsed");
    const turns = run.filter((n) => n.classList.contains("msg-user")).length;
    const toggle = el("button", "rewound-toggle");
    toggle.type = "button";
    toggle.appendChild(el("span", "rewound-chev", "▸"));
    toggle.appendChild(el("span", "rewound-toggle-label",
      turns === 1 ? "1 discarded turn (rewound)" : turns + " discarded turns (rewound)"));
    toggle.addEventListener("click", () => group.classList.toggle("collapsed"));
    const body = el("div", "rewound-body");

    T.inner.insertBefore(group, first);
    group.appendChild(toggle);
    group.appendChild(body);
    run.forEach((n) => body.appendChild(n));
    if (marker && marker.classList && marker.classList.contains("cp-rewind-marker"))
      marker.parentNode.removeChild(marker);
  }

  /**
   * The "Rewound to checkpoint …" line in the transcript. Reads like a system note, but a chevron
   * reveals which files the rewind touched — with the same `+n/−m` figures the dialog showed.
   */
  function buildRewindNote(m) {
    const files = m.files || [];
    const text = (m.text || "") + (m.undone ? " (undone)" : "");
    const wrap = el("div", "sys-note rewind-note collapsed");
    if (m.id) wrap.dataset.noteId = m.id;
    if (!files.length) {
      wrap.appendChild(el("span", "rewind-note-text", text));
      return wrap;
    }
    const head = el("button", "rewind-note-head");
    head.type = "button";
    head.appendChild(el("span", "rewound-chev", "▸"));
    head.appendChild(el("span", "rewind-note-text", text));
    head.addEventListener("click", () => wrap.classList.toggle("collapsed"));
    wrap.appendChild(head);

    const list = el("div", "rewind-note-files");
    files.forEach((f) => {
      const row = el("div", "cp-file cp-file-static");
      const nameEl = el("span", "cp-file-name", f.path);
      nameEl.title = f.path;
      row.appendChild(nameEl);
      const untouched = f.action === "skipped" || f.action === "kept";
      const statusEl = el("span", "cp-file-status", untouched ? f.action : f.action === "deleted" ? "removed" : "restored");
      if (f.reason) { statusEl.title = f.reason; nameEl.title = f.path + "\n" + f.reason; }
      row.appendChild(statusEl);
      if (!untouched) {
        if (f.binary) {
          row.appendChild(el("span", "cp-file-bin", "binary"));
        } else {
          row.appendChild(el("span", "cp-file-add", "+" + (f.added || 0)));
          row.appendChild(el("span", "cp-file-del", "−" + (f.removed || 0)));
        }
      }
      const openBtn = openFileButton(joinCwd(f.path));
      if (openBtn) row.appendChild(openBtn);
      list.appendChild(row);
    });
    wrap.appendChild(list);
    return wrap;
  }

  /** "Undo rewind" sits on the one rewind that can still be undone — the host decides (null = none any more). */
  function applyUndoableRewind(id) {
    Array.prototype.forEach.call(T.inner.querySelectorAll(".rewind-undo"), (b) => b.remove());
    const note = id && T.inner.querySelector('.rewind-note[data-note-id="' + cssEscape(id) + '"]');
    if (!note) return;
    const btn = el("button", "rewind-undo", "Undo rewind");
    btn.type = "button";
    btn.title = "Bring back the files and turns this rewind discarded — possible until the next prompt";
    btn.addEventListener("click", () => { btn.disabled = true; post("rewind.undo", { id }); });
    note.insertBefore(btn, note.querySelector(".rewind-note-files"));
  }

  function confirmRewindUndo(id, files) {
    const btn = T.inner.querySelector(".rewind-undo");
    if (btn) btn.disabled = false;
    const tab = T.id;
    const shown = files.slice(0, 10).join("\n") + (files.length > 10 ? "\n… and " + (files.length - 10) + " more" : "");
    openConfirmModal({
      title: "Undo rewind",
      message: (files.length === 1 ? "This file was" : "These files were") + " changed after the rewind. Undoing it overwrites "
        + "those changes:\n\n" + shown,
      confirmLabel: "Overwrite and undo",
      danger: true,
      onConfirm: () => post("rewind.undo", { id, force: true, tab }),
    });
  }

  function rewindUndone(id) {
    unwrapRewoundGroups();
    Array.prototype.forEach.call(T.inner.querySelectorAll('[data-rewound-by="' + cssEscape(id) + '"]'), (node) => {
      if (node.classList.contains("cp-rewind-marker")) { node.remove(); return; }
      node.classList.remove("rewound");
      delete node.dataset.rewoundBy;
    });
    const text = T.inner.querySelector('.rewind-note[data-note-id="' + cssEscape(id) + '"] .rewind-note-text');
    if (text) text.textContent += " (undone)";
    // the prompt the rewind put back into the composer is part of the conversation again
    const prompt = T.rewoundPrompt;
    T.rewoundPrompt = "";
    if (!prompt) return;
    if (!isActiveTab()) {
      if (T.composer && T.composer.text === prompt) T.composer = null;
    } else if (input.value === prompt) {
      input.value = "";
      autoGrow();
      updateSendEnabled();
    }
  }

  /** Absolute path for a repo-relative checkpoint path (so "open in VS" works). */
  function joinCwd(rel) {
    if (!rel) return "";
    if (!state.cwd) return rel;
    const sep = state.cwd.indexOf("/") >= 0 && state.cwd.indexOf("\\") < 0 ? "/" : "\\";
    const normalized = sep === "\\" ? String(rel).replace(/\//g, "\\") : String(rel);
    return state.cwd.replace(/[\\/]+$/, "") + sep + normalized;
  }

  // -------------------------------------------------------------------------
  // Status (§5.5)
  // -------------------------------------------------------------------------
  const STATUS_TEXT = {
    ready: "Ready",
    working: "Working…",
    "waiting-permission": "Awaiting approval",
    error: "Error",
  };
  // `detail` (optional): the longer explanation, shown only as the tooltip — the statusbar stays short.
  function applyStatus(s, text, detail) {
    const prev = state.status;
    state.status = s;
    T.statusText = text;
    T.statusDetail = detail;
    // A new turn is starting (idle/error → working, not a mid-turn permission round-trip) → forget the
    // previous turn's footer refs so its footer stays put and only THIS turn's footer collapses.
    if (s === "working" && prev !== "working" && prev !== "waiting-permission") {
      T.curTurnDivider = null;
      T.curTurnFooter = null;
      setPromptSuggestion(""); // a suggestion predicts the prompt for the turn that just ended
      T.stopRequested = false;
      T.hasWorked = true;
    }
    // Turn no longer active (ended / errored / interrupted) → clear the running-agents list; a stray
    // agent whose result was missed can't outlive the turn.
    if (s !== "working" && s !== "waiting-permission") clearRunningAgents();
    renderStatusChrome();
    if (isTurnActive()) clearEmptyState();
    renderStage();
    updateSendEnabled(); // send ↔ queue ↔ un-queue
    updateTurnLocks();
    const wasActive = prev === "working" || prev === "waiting-permission";
    if (wasActive && !isTurnActive() && !isActiveTab()) { T.unseen = true; renderTabStrip(); }
    if (wasActive && !isTurnActive()) sendQueuedPrompt(s);
    // permission expiry: status moved away while one or more cards are still open
    // (host abandoned them — e.g. turn ended/errored). Expire every still-pending card.
    // Cards the user just answered are already removed from the set, so they're untouched.
    if (prev === "waiting-permission" && s !== "waiting-permission" && state.pendingPermissions.size) {
      Array.from(state.pendingPermissions).forEach(expirePermissionCard);
    }
    // orphaned thinking: the turn reached a terminal state (Stop/error/normal end) — drop any
    // "✻ Thinking…" line that never got a thinking.end (interrupted turns emit none).
    if (s !== "working" && s !== "waiting-permission") finalizeActiveThinking();
    // same for a streaming answer: a stopped turn's killed CLI often sends no assistant.end, which left the
    // blinking caret behind and the text un-rendered (raw markdown) — finish it like a normal end
    if (s !== "working" && s !== "waiting-permission") finalizeActiveAssistant();
    // same for tool cards that never got a tool.result (Stop mid-command: the killed CLI sends none)
    if (s === "ready" || s === "error") finalizeRunningToolCards();
  }

  /** The statusbar's state dot + text show the active tab's status. */
  function renderStatusChrome() {
    if (!isActiveTab()) return;
    const s = state.status;
    statusbar.setAttribute("data-state", s);
    statusText.textContent = T.statusText || STATUS_TEXT[s] || s;
    statusText.title = T.statusDetail || statusText.textContent; // the text may be cut in a narrow panel
  }

  // The rocket and the astronaut above the composer (stage.js) show the active tab. The stop button there is the turn's stop: the
  // send button stays free for queuing the next prompt.
  const stage = window.AstroStage.create(document.getElementById("stage"), { config: CPFC_CFG, onStop: () => requestStop() });
  const STAGE_STATE = { working: "work", "waiting-permission": "ask", error: "error" };
  function renderStage() {
    if (isActiveTab()) stage.set(T.id, STAGE_STATE[state.status] || "idle", T.stopRequested ? "stopped" : "done");
  }
  function updateStopTitle() {
    if (isActiveTab()) stage.stopTitle(state.queued ? "Stop the turn — the queued prompt is not sent and stays in the input" : "Stop the turn");
  }

  /** ≥75% warn (yellow), ≥90% crit (red) — applied to the S/W usage meters. */
  function setMeterLevel(meterEl, pct) {
    meterEl.classList.toggle("crit", pct >= 90);
    meterEl.classList.toggle("warn", pct >= 75 && pct < 90);
  }

  function updateStatusbar() {
    renderMeter(statusSession, meterSession, labelSession, "Session",
      state.limits.sessionPct, state.limits.sessionResetsAt, state.limits.sessionFetchedAt);
    renderMeter(statusWeekly, meterWeekly, labelWeekly, "Weekly",
      state.limits.weeklyPct, state.limits.weeklyResetsAt, state.limits.weeklyFetchedAt);
    renderContextMeter();
    if (state.plan) {
      planLabel.textContent = state.plan;
      planBadge.title = state.plan;
      planBadge.hidden = false;
    } else {
      planBadge.hidden = true;
    }
  }

  /** "Session 12%" — the name's tail is its own span, so a narrow panel can shorten it to "S 12%" (CSS). */
  function setMeterLabel(labelEl, name, value) {
    labelEl.textContent = name[0];
    labelEl.appendChild(el("span", "meter-name-rest", name.slice(1)));
    labelEl.appendChild(document.createTextNode(" " + value));
  }

  // Renders one usage meter. A window with no fetched value yet (fetchedAt null — e.g. right after VS
  // startup, before the first /usage report lands, or in API-key mode) shows a dimmed "—" instead of a
  // solid 0%, so an unknown value never reads as "nothing used". Once a real percentage arrives (0%
  // included — SessionFetchedAt is only set for a genuinely reported window) it renders normally, and
  // still dims via .stale if /usage later keeps dropping that window (isStaleUsage).
  function renderMeter(meterEl, fillEl, labelEl, name, pct, resetsAt, fetchedAt) {
    if (!hasUsageData(fetchedAt)) {
      fillEl.style.width = "0%";
      setMeterLabel(labelEl, name, "—");
      meterEl.classList.remove("warn", "crit");
      meterEl.classList.add("stale");
      meterEl.title = name + " usage: not available yet (waiting for the first /usage report)";
      return;
    }
    const p = clampPct(pct);
    fillEl.style.width = p + "%";
    setMeterLabel(labelEl, name, p + "%");
    setMeterLevel(meterEl, p);
    const stale = isStaleUsage(fetchedAt);
    meterEl.classList.toggle("stale", stale);
    meterEl.title = meterTooltip(name + " usage", p, resetsAt, fetchedAt, stale);
  }

  // True once a window has a real fetched value (parseable timestamp). null/absent = never reported.
  function hasUsageData(fetchedAt) {
    if (!fetchedAt) return false;
    return !isNaN(Date.parse(fetchedAt));
  }

  // -------------------------------------------------------------------------
  // Context meter (statusbar) + breakdown popover. The CLI answers a get_context_usage request after
  // every turn (host→web context.usage); without one yet (old CLI, session from before) the meter
  // falls back to the last turn's context size against the model's context window.
  // -------------------------------------------------------------------------
  function contextFigures() {
    const u = state.contextUsage;
    if (u && u.maxTokens > 0) return { used: u.totalTokens || 0, max: u.maxTokens };
    if (state.contextWindow > 0 && state.contextTokens > 0) return { used: state.contextTokens, max: state.contextWindow };
    return null;
  }

  function renderContextMeter() {
    if (!statusContext || !isActiveTab()) return;
    const f = contextFigures();
    if (!f) {
      meterContext.style.width = "0%";
      setMeterLabel(labelContext, "Context", "—");
      statusContext.classList.remove("warn", "crit");
      statusContext.classList.add("stale");
      statusContext.title = "Context usage: available after the first turn";
      return;
    }
    // CLI percentage when present (matches its own /context), else computed
    const raw = state.contextUsage && state.contextUsage.maxTokens > 0 && state.contextUsage.percentage != null
      ? state.contextUsage.percentage : f.used / f.max * 100;
    const p = clampPct(raw);
    meterContext.style.width = p + "%";
    setMeterLabel(labelContext, "Context", p + "%");
    statusContext.classList.remove("stale");
    setMeterLevel(statusContext, p);
    statusContext.title = "Context: " + formatTokensShort(f.used) + " / " + formatTokensShort(f.max)
      + " tokens (" + p + "%) · click for the breakdown";
  }

  function onContextUsage(m) {
    // (no session check here: the host stops forwarding a process's events once it switches sessions)
    if (!m.usage) return;
    state.contextUsage = m.usage;
    if (m.usage.maxTokens > 0) state.contextWindow = m.usage.maxTokens;
    renderContextMeter();
    // refresh an open breakdown in place
    if (openOverlay && openOverlay.el.classList.contains("ctx-pop")) openContextPopover();
  }

  /** 188934 → "188.9k", 1000000 → "1M", 900 → "900". */
  function formatTokensShort(n) {
    n = Number(n) || 0;
    if (n >= 1e6) return (Math.round(n / 1e5) / 10).toString().replace(/\.0$/, "") + "M";
    if (n >= 1e4) return (Math.round(n / 100) / 10).toFixed(1).replace(/\.0$/, "") + "k";
    if (n >= 1e3) return (Math.round(n / 100) / 10).toFixed(1) + "k";
    return String(Math.round(n));
  }

  // Category → swatch colour (like the CLI's /context grid: the big four coloured, the rest grey).
  const CTX_COLORS = {
    "Messages": "var(--ctx-messages)",
    "System tools": "var(--ctx-system-tools)",
    "MCP tools": "var(--ctx-mcp-tools)",
    "System prompt": "var(--ctx-system-prompt)",
  };
  function ctxColor(cat) {
    if (cat.kind === "free") return "var(--ctx-free)";
    if (cat.kind === "buffer") return "var(--ctx-buffer)";
    if (cat.kind === "deferred") return "var(--ctx-deferred)";
    return CTX_COLORS[cat.name] || "var(--ctx-other)";
  }

  /** noFetch: a re-render because autocompact.state arrived — don't ask the host again. */
  function openContextPopover(noFetch) {
    const pop = el("div", "popover ctx-pop");
    pop.setAttribute("role", "dialog");
    pop.setAttribute("aria-label", "Context usage");
    const u = state.contextUsage;
    const f = contextFigures();

    pop.appendChild(el("div", "ctx-title", "Context"));
    if (!f) {
      pop.appendChild(el("div", "ctx-note", "Shown after the first turn of this conversation."));
      openPopover(statusContext, pop, { side: "top", align: "end", grow: true });
      return;
    }
    const pct = clampPct(u && u.maxTokens > 0 && u.percentage != null ? u.percentage : f.used / f.max * 100);
    const head = el("div", "ctx-head");
    head.appendChild(el("span", "ctx-used", pct + "% used"));
    head.appendChild(el("span", "ctx-total", formatTokensShort(f.used) + " / " + formatTokensShort(f.max)));
    pop.appendChild(head);

    const bar = el("div", "ctx-bar");
    pop.appendChild(bar);
    const seg = (tokens, color, title) => {
      const s = el("span", "ctx-seg");
      s.style.width = Math.max(0, Math.min(100, tokens / f.max * 100)) + "%";
      s.style.background = color;
      if (title) s.title = title;
      bar.appendChild(s);
    };

    if (!u || !Array.isArray(u.categories) || !u.categories.length) {
      seg(f.used, "var(--ctx-messages)");
      pop.appendChild(ctxFooter("The breakdown by category follows after the next turn.", pct));
      openPopover(statusContext, pop, { side: "top", align: "end", grow: true });
      return;
    }

    // used (largest first) → autocompact buffer → free → deferred tool definitions (not in the context)
    const rank = { used: 0, buffer: 1, free: 2, deferred: 3 };
    const cats = u.categories.slice().sort((a, b) =>
      (rank[a.kind] ?? 0) - (rank[b.kind] ?? 0) || (a.kind === "used" ? b.tokens - a.tokens : 0));
    cats.filter((c) => c.kind === "used" || c.kind === "buffer").forEach((c) =>
      seg(c.tokens, ctxColor(c), c.name + " · " + formatTokensShort(c.tokens)));

    const table = el("div", "ctx-rows");
    cats.forEach((c) => {
      if (c.kind === "deferred" && !table.querySelector(".ctx-sep")) table.appendChild(el("div", "ctx-sep"));
      const row = el("div", "ctx-row" + (c.kind === "deferred" ? " deferred" : ""));
      const sw = el("span", "ctx-swatch");
      sw.style.background = ctxColor(c);
      row.appendChild(sw);
      row.appendChild(el("span", "ctx-name", c.name));
      row.appendChild(el("span", "ctx-tok", formatTokensShort(c.tokens)));
      row.appendChild(el("span", "ctx-pct", c.kind === "deferred" ? "—" : (c.tokens / f.max * 100).toFixed(1) + "%"));
      if (c.kind === "deferred") row.title = "Tool definitions loaded only when needed — not part of the context yet";
      table.appendChild(row);
    });
    pop.appendChild(table);

    // detail lists, collapsed (like the app's "MCP tools / Memory files / Custom agents" expanders)
    const details = [
      ["MCP servers", u.mcpServers, (i) => i.count ? i.count + (i.count === 1 ? " tool" : " tools") : ""],
      ["Memory files", u.memoryFiles, (i) => i.detail || ""],
      ["Custom agents", u.agents, (i) => i.detail || ""],
      ["Skills", u.skills, (i) => i.detail || ""],
    ];
    details.forEach(([label, items, sub]) => {
      if (!Array.isArray(items) || !items.length) return;
      const d = el("details", "ctx-details");
      const sum = el("summary", null);
      sum.appendChild(el("span", "ctx-name", label));
      sum.appendChild(el("span", "ctx-count", String(items.length)));
      d.appendChild(sum);
      items.slice().sort((a, b) => (b.tokens || 0) - (a.tokens || 0)).forEach((i) => {
        const r = el("div", "ctx-item");
        const name = el("span", "ctx-item-name", i.name);
        const s = sub(i);
        name.title = s ? i.name + "\n" + s : i.name;
        r.appendChild(name);
        r.appendChild(el("span", "ctx-tok", formatTokensShort(i.tokens)));
        d.appendChild(r);
      });
      d.addEventListener("toggle", () => openOverlay && openOverlay.reposition());
      pop.appendChild(d);
    });

    if (u.model) {
      pop.appendChild(autoCompactRow(u.model));
      if (!noFetch) post("autocompact.get", { model: u.model }); // the settings may have changed outside VS
    }

    const foot = [];
    if (u.model) foot.push(u.model);
    if (u.autoCompactEnabled && u.autoCompactThreshold > 0) foot.push("autocompact at " + formatTokensShort(u.autoCompactThreshold));
    foot.push("as of the last turn");
    pop.appendChild(ctxFooter(foot.join(" · "), pct));

    openPopover(statusContext, pop, { side: "top", align: "end", grow: true });
  }

  // ───────── Autocompact window (autoCompactWindow in ~/.claude/settings.json) ─────────
  // The host reads/writes the CLI's settings (Core/AutoCompactSettings); the answer is autocompact.state.
  let autoCompactCfg = null;
  const AUTOCOMPACT_STEPS = [100000, 150000, 200000, 250000, 300000, 400000, 500000, 600000, 700000, 800000, 900000, 1000000];

  function canonicalModel(model) { return String(model || "").replace(/\[.*$/, "").replace(/-\d{8}$/, ""); }

  function applyAutoCompactState(m) {
    autoCompactCfg = m;
    if (openOverlay && openOverlay.el.classList.contains("ctx-pop")) openContextPopover(true);
  }

  function autoCompactRow(model) {
    const wrap = el("div", "ctx-ac");
    const row = el("div", "ctx-ac-row");
    const label = el("span", "ctx-name", "Autocompact window");
    label.title = "How much of the context window Claude Code fills before it compacts the conversation "
      + "(autoCompactWindow). Auto uses the window tuned for the model.";
    row.appendChild(label);
    const sel = document.createElement("select");
    sel.className = "ctx-ac-select";
    row.appendChild(sel);
    wrap.appendChild(row);

    const cfg = autoCompactCfg && autoCompactCfg.model === canonicalModel(model) ? autoCompactCfg : null;
    if (!cfg) {
      sel.appendChild(new Option("…", ""));
      sel.disabled = true;
      return wrap;
    }
    const cur = cfg.userWindow > 0 ? Number(cfg.userWindow) : null;
    sel.appendChild(new Option("Auto (model default)", "auto"));
    const steps = AUTOCOMPACT_STEPS.slice();
    if (cur && steps.indexOf(cur) < 0) { steps.push(cur); steps.sort((a, b) => a - b); }
    steps.forEach((v) => sel.appendChild(new Option(formatTokensShort(v), String(v))));
    sel.value = cur ? String(cur) : "auto";
    sel.disabled = !!cfg.envSet;
    sel.addEventListener("change", () => {
      sel.disabled = true; // until the host confirms with autocompact.state
      post("autocompact.set", { model: model, value: sel.value });
    });

    const note = (text, cls) => wrap.appendChild(el("div", "ctx-ac-note" + (cls ? " " + cls : ""), text));
    const fmt = (w) => (w > 0 ? formatTokensShort(w) : "auto");
    if (cfg.error) note(cfg.error, "err");
    if (cfg.envSet) {
      note("CLAUDE_CODE_AUTO_COMPACT_WINDOW=" + (cfg.envValue || "") + " is set and takes precedence. Unset it to change this here.", "warn");
    } else if (cfg.overrideScope) {
      note("Overridden by this solution's " + (cfg.overrideScope === "local" ? ".claude/settings.local.json" : ".claude/settings.json")
        + " (" + fmt(cfg.overrideWindow) + ").", "warn");
    } else {
      note("Saved in ~/.claude/settings.json" + (cfg.perModel ? " for " + cfg.model : "")
        + " · applies from the next turn · capped at the model's context size");
    }
    return wrap;
  }

  // Footer of the breakdown: the note plus "Compact" (runs /compact like the slash menu — without the
  // active-file reference a typed prompt would get). Highlighted from 75 %, locked while a turn runs.
  function ctxFooter(note, pct) {
    const foot = el("div", "ctx-foot");
    foot.appendChild(el("div", "ctx-note", note));
    const btn = el("button", "ctx-compact" + (pct >= 75 ? " hot" : ""), "Compact");
    btn.type = "button";
    const locked = isTurnActive() || state.remoteActive || T.elsewhere;
    btn.disabled = locked;
    btn.title = locked
      ? "Available once the current turn has finished"
      : "Run /compact: Claude summarizes the conversation so far to free up context";
    btn.addEventListener("click", () => {
      if (isTurnActive() || state.remoteActive || T.elsewhere) return;
      closeAllOverlays();
      runSlash("/compact");
    });
    foot.appendChild(btn);
    return foot;
  }

  if (statusContext) {
    statusContext.addEventListener("click", () => {
      if (openOverlay && openOverlay.el.classList.contains("ctx-pop")) { closeAllOverlays(); return; }
      openContextPopover();
    });
  }

  // -------------------------------------------------------------------------
  // Active-file reference chip (right of the slash button) — auto-adds the active
  // editor file to each prompt; click toggles the setting (strike-through = off).
  // -------------------------------------------------------------------------
  function applyActiveFile(m) {
    state.activeFile = {
      name: m.name || null,
      path: m.path || null,
      optionEnabled: m.optionEnabled !== false, // option off → feature off, chip hidden
      enabled: m.enabled !== false,             // per-session toggle (strike-through)
      lines: m.lines || null,                   // selected line range, e.g. "10-20"
    };
    renderActiveFileChip();
  }

  function renderActiveFileChip() {
    const af = state.activeFile;
    // Option off (master switch) or no active file → chip hidden entirely.
    if (!af.name || !af.optionEnabled) { activeFileChip.hidden = true; return; }
    activeFileChip.hidden = false;
    activeFileName.textContent = af.name;
    activeFileLines.textContent = af.lines ? ":" + af.lines : "";
    activeFileLines.hidden = !af.lines; // fixed-width, stays visible while the name truncates
    activeFileChip.classList.toggle("off", !af.enabled);
    activeFileChip.setAttribute("aria-pressed", af.enabled ? "true" : "false");
    const what = af.name + (af.lines ? " (lines " + af.lines + ")" : "");
    activeFileChip.title = (af.enabled
      ? "Referencing " + what + " in your prompts"
      : what + " is not referenced this session")
      + "\n" + (af.path || "") + "\nClick to " + (af.enabled ? "disable" : "enable")
      + " for this session (change the default in options)";
  }

  activeFileChip.addEventListener("click", () => {
    if (activeFileChip.disabled) return;
    const enabled = !state.activeFile.enabled;
    state.activeFile.enabled = enabled; // optimistic; host echoes via activeFile
    renderActiveFileChip();
    post("activeFile.setEnabled", { enabled });
  });


  function clampPct(v) { v = Number(v) || 0; return Math.max(0, Math.min(100, Math.round(v))); }

  /** Meter tooltip: "Session usage: 12% · resets 14:30" (reset time optional). */
  function meterTooltip(label, pct, resetsAt, fetchedAt, stale) {
    let s = label + ": " + pct + "%";
    const d = resetsAt ? new Date(resetsAt) : null;
    if (d && !isNaN(d.getTime())) s += " · resets " + formatResetTime(d);
    const f = fetchedAt ? new Date(fetchedAt) : null;
    if (f && !isNaN(f.getTime())) {
      s += " · updated " + f.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
      if (stale) s += " (may be out of date)";
    }
    return s;
  }

  // A usage window is "stale" once /usage has failed to report it for a while (the block is
  // dropped sporadically). We keep showing the last-known value but flag it. null = never fetched.
  const USAGE_STALE_MS = 5 * 60 * 1000;
  function isStaleUsage(fetchedAt) {
    if (!fetchedAt) return false;
    const t = Date.parse(fetchedAt);
    return !isNaN(t) && (Date.now() - t) > USAGE_STALE_MS;
  }

  /** Local time for today, "tomorrow 14:30", weekday+date beyond that. */
  function formatResetTime(d) {
    const now = new Date();
    const time = d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
    if (d.toDateString() === now.toDateString()) return time;
    const tomorrow = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
    if (d.toDateString() === tomorrow.toDateString()) return "tomorrow " + time;
    return d.toLocaleDateString([], { weekday: "short", month: "short", day: "numeric" }) + " " + time;
  }

  /** Tool/thinking cards start expanded only in "detailed"; class suffix for card creation. */
  function collapsedInit() { return state.verbosity === "detailed" ? "" : " collapsed"; }

  /**
   * Verbosity:
   *  - compact  → hides system notes, thinking and every tool card that doesn't need the user (finished
   *               ones, incl. auto-accepted edits, and the todo card); approvals, questions and a running
   *               command stay (CSS .v-compact)
   *  - normal   → everything shown; thinking + tool cards collapsed (click to expand)
   *  - detailed → thinking + tool cards expanded by default (input/output visible)
   * Switching re-applies the density to cards already in the transcript (todo cards stay open).
   */
  function applyVerbosity() {
    root.classList.toggle("v-compact", state.verbosity === "compact");
    root.classList.toggle("v-detailed", state.verbosity === "detailed");
    const expand = state.verbosity === "detailed";
    T.inner.querySelectorAll(".thinking-card, .tool-card:not(.todo-card)")
      .forEach((c) => c.classList.toggle("collapsed", !expand));
    // re-apply attachment-preview defaults for the new verbosity (lazy-loads any newly opened),
    // then the row fit again (more than ATT_MAX_ROWS rows → the group collapses)
    T.inner.querySelectorAll(".msg-attachments").forEach((group) => {
      group.dataset.userToggled = "";
      group.querySelectorAll(":scope > .att-item.att-expandable").forEach((item) => {
        if (typeof item.attSetOpen === "function") item.attSetOpen(attDefaultOpen(item.dataset.kind || ""));
      });
      startAttachmentFit(group);
    });
  }
  function formatNum(n) { return (Number(n) || 0).toLocaleString("en-US"); }

  // -------------------------------------------------------------------------
  // Chat strip (header) — the latest chats, at most 10. The host owns the list and its order (tabs.state); a click
  // switches at once and tells the host (tab.select). As many are shown as fit (fitStrip), the rest is at the top of the
  // history. Each chat shows its title and a status marker: working (spinner), needs you (permission / question / plan,
  // orange), finished while you were elsewhere (green), error (red). Rename: the pencil of the active chat or a double-click.
  // Remote Control: the broadcast icon next to the pencil; while it runs in a chat it stays visible in the accent color.
  // Drag & drop reorders, or drops a chat on the history / archive button; right-click has the same as a menu.
  // -------------------------------------------------------------------------
  const tabStripEl = $("tab-strip");
  const transcriptHost = firstTranscriptInner.parentNode; // where the tabs' transcript containers live
  const CHAT_MIN = 90, CHAT_MIN_ACTIVE = 112; // readable widths incl. the gap — keep in step with app.css (.chat-tab min-width)
  const stripRoom = { header: 0, buttons: 0 };

  function tabMarker(tab) {
    if (tab.remoteActive) return ""; // its broadcast icon shows that
    if (tab.status === "waiting-permission") return "attention";
    if (tab.status === "working" || tab.elsewhere) return "working";
    if (tab.status === "error" && tab !== activeTab) return "error";
    if (tab.unseen) return "done";
    return "";
  }
  const TAB_MARKER_TITLES = {
    attention: "Claude needs you here (approval, question or plan)",
    working: "Claude is working",
    error: "The last turn ended with an error",
    done: "Finished — not seen yet",
  };

  /** Text or attachments in the composer that were not sent. */
  function hasDraft(tab) {
    const text = tab === activeTab ? input.value : tab.composer ? tab.composer.text : "";
    return tab.attachments.length > 0 || /\S/.test(text || "");
  }

  /** Measures the header. On a resize only: reading sizes on every keystroke would lay out the whole page. */
  function measureHeader() {
    const header = $("header");
    const style = getComputedStyle(header);
    stripRoom.header = header.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
    stripRoom.buttons = 0;
    header.querySelectorAll(".strip-actions, .header-actions").forEach((x) => { stripRoom.buttons += x.offsetWidth + (parseFloat(style.columnGap) || 0); });
  }

  /** Which chats fit? From left to right, but never without the one on screen and those that need to be seen. */
  function fitStrip() {
    if (!stripRoom.header) measureHeader();
    let room = stripRoom.header ? stripRoom.header - stripRoom.buttons : Infinity;
    const must = (tab) => tab === activeTab || !!tabMarker(tab) || !!tab.remoteMsg || tab.backgroundTasks.length > 0
      || tab.turnReview.files.length > 0 || tab.queued || hasDraft(tab);
    tabs.forEach((tab) => {
      tab.fits = must(tab);
      if (tab.fits) room -= tab === activeTab ? CHAT_MIN_ACTIVE : CHAT_MIN;
    });
    tabStripEl.classList.toggle("squeezed", room < 0);
    for (const tab of tabs) {
      if (tab.fits) continue;
      if (room < CHAT_MIN) break; // the ones further right don't jump ahead
      tab.fits = true;
      room -= CHAT_MIN;
    }
  }
  function visibleTabs() { return tabs.filter((tab) => tab.fits); }

  function renderTabStrip() {
    if (!tabStripEl || stripDrag) return; // the strip holds still while a chat is dragged
    fitStrip();
    const shown = visibleTabs();
    tabs.forEach((tab, i) => {
      const draft = hasDraft(tab);
      if (draft !== tab.draftSent) { tab.draftSent = draft; post("tab.draft", { tab: tab.id, draft }); } // it keeps its place then
      let node = tab.stripEl;
      if (!node) {
        node = tab.stripEl = el("div", "chat-tab");
        node.setAttribute("role", "tab");
        node.appendChild(el("span", "chat-tab-mark"));
        node.appendChild(el("span", "chat-tab-title"));
        const rename = el("button", "chat-tab-btn chat-tab-rename");
        rename.type = "button";
        rename.title = "Rename this chat";
        rename.setAttribute("aria-label", "Rename this chat");
        rename.appendChild(svg('<path d="M4 20h4L18 10l-4-4L4 16z"/><path d="M13 7l4 4"/>', { width: 11, height: 11, "stroke-width": 1.8 }));
        rename.addEventListener("click", (e) => { e.stopPropagation(); if (tab === activeTab) openRenameModal(); });
        node.appendChild(rename);
        const remote = el("button", "chat-tab-btn chat-tab-remote");
        remote.type = "button";
        remote.appendChild(svg('<circle cx="12" cy="12" r="2"/><path d="M16.24 7.76a6 6 0 0 1 0 8.49M7.76 16.24a6 6 0 0 1 0-8.49M19.07 4.93a10 10 0 0 1 0 14.14M4.93 19.07a10 10 0 0 1 0-14.14"/>', { width: 13, height: 13, "stroke-width": 2 }));
        remote.addEventListener("click", (e) => { e.stopPropagation(); onTabRemoteClick(tab); });
        node.appendChild(remote);
        node.addEventListener("click", () => { if (!stripDragged) selectTab(tab); });
        node.addEventListener("keydown", (e) => onStripKey(e, tab));
        node.addEventListener("pointerdown", (e) => onStripPointerDown(e, tab));
        node.addEventListener("mousedown", (e) => { if (e.button === 1) e.preventDefault(); }); // no auto-scroll
        node.addEventListener("auxclick", (e) => { if (e.button === 1) { e.preventDefault(); requestTakeOut(tab, "history"); } });
        node.addEventListener("contextmenu", (e) => { e.preventDefault(); e.stopPropagation(); openChatMenu(e, tab); });
        node.addEventListener("dblclick", (e) => {
          if (tab !== activeTab || e.target.closest(".chat-tab-btn")) return;
          openRenameModal();
        });
      }
      if (tabStripEl.children[i] !== node) tabStripEl.insertBefore(node, tabStripEl.children[i] || null);
      node.hidden = !tab.fits;
      const title = tab.title || "Untitled";
      node.querySelector(".chat-tab-title").textContent = title;
      const marker = tabMarker(tab);
      const mark = node.querySelector(".chat-tab-mark");
      mark.className = "chat-tab-mark" + (marker ? " " + marker : "");
      node.title = title + (marker ? " — " + TAB_MARKER_TITLES[marker] : "") + (shown.length > 1 && tab.fits ? " (Alt+" + ((shown.indexOf(tab) + 1) % 10) + ")" : "");
      const remoteBtn = node.querySelector(".chat-tab-remote");
      const remoteOn = !!tab.remoteMsg; // running, starting, or waiting for the turn to end
      remoteBtn.classList.toggle("on", remoteOn);
      remoteBtn.setAttribute("aria-pressed", remoteOn ? "true" : "false");
      remoteBtn.title = !remoteOn ? "Remote control — continue this chat on your phone"
        : tab !== activeTab ? "Remote control is on in this chat"
        : "Remote control is on — click to show/hide the code";
      remoteBtn.setAttribute("aria-label", "Remote control");
      node.classList.toggle("active", tab === activeTab);
      node.setAttribute("aria-selected", tab === activeTab ? "true" : "false");
      node.tabIndex = tab === activeTab ? 0 : -1; // arrow keys move between them
      node.classList.toggle("single", shown.length === 1); // like a title
    });
    // drop the nodes of chats that left
    Array.prototype.slice.call(tabStripEl.children).forEach((node) => {
      if (!tabs.some((tab) => tab.stripEl === node)) node.remove();
    });
    refreshChatsPanel(); // what does not fit is listed there
  }

  function onStripKey(e, tab) {
    if (e.target !== tab.stripEl || e.ctrlKey || e.altKey) return;
    const step = e.key === "ArrowRight" ? 1 : e.key === "ArrowLeft" ? -1 : 0;
    if (!step) return;
    e.preventDefault();
    const shown = visibleTabs();
    selectTab(shown[(shown.indexOf(tab) + step + shown.length) % shown.length]);
    activeTab.stripEl.focus();
  }

  // ── drag & drop ──────────────────────────────────────────────────────────
  // Pointer events, not HTML5 drag: that one belongs to the file drop, and WebView2 hands it to Visual Studio.
  let stripDrag = null;      // { tab, ghost, marker, before, target }
  let stripDragged = false;  // swallows the click that follows a drop

  function onStripPointerDown(e, tab) {
    if (e.button !== 0 || e.target.closest(".chat-tab-btn")) return;
    const node = tab.stripEl, startX = e.clientX, startY = e.clientY;
    stripDragged = false;
    const move = (ev) => {
      if (!stripDrag) {
        if (Math.abs(ev.clientX - startX) + Math.abs(ev.clientY - startY) < 6) return;
        beginStripDrag(tab);
      }
      moveStripDrag(ev);
    };
    const end = (ev) => {
      node.removeEventListener("pointermove", move);
      node.removeEventListener("pointerup", end);
      node.removeEventListener("pointercancel", end);
      document.removeEventListener("keydown", cancel, true);
      if (stripDrag) finishStripDrag(ev.type === "pointerup");
    };
    const cancel = (ev) => {
      if (ev.key !== "Escape" || !stripDrag) return;
      ev.preventDefault();
      ev.stopPropagation();
      end({ type: "cancel" });
    };
    node.setPointerCapture(e.pointerId);
    node.addEventListener("pointermove", move);
    node.addEventListener("pointerup", end);
    node.addEventListener("pointercancel", end);
    document.addEventListener("keydown", cancel, true);
  }

  function beginStripDrag(tab) {
    closeAllOverlays();
    const ghost = el("div", "strip-ghost", tab.title || "Untitled");
    const marker = el("div", "strip-drop");
    marker.hidden = true;
    document.body.appendChild(ghost);
    $("header").appendChild(marker);
    tab.stripEl.classList.add("dragging");
    [$("btn-history"), $("btn-archive")].forEach((b) => b.classList.add("drop-target"));
    stripDrag = { tab, ghost, marker, before: undefined, target: null };
    stripDragged = true;
  }

  function moveStripDrag(e) {
    const d = stripDrag;
    d.ghost.style.left = Math.min(e.clientX + 10, window.innerWidth - d.ghost.offsetWidth - 4) + "px";
    d.ghost.style.top = e.clientY + 12 + "px";
    const over = (b) => {
      const r = b.getBoundingClientRect();
      return e.clientX >= r.left - 2 && e.clientX <= r.right + 2 && e.clientY >= r.top - 8 && e.clientY <= r.bottom + 8;
    };
    const history = $("btn-history"), archive = $("btn-archive");
    d.target = over(history) ? "history" : over(archive) ? "archive" : null;
    history.classList.toggle("drop-over", d.target === "history");
    archive.classList.toggle("drop-over", d.target === "archive");
    const header = $("header").getBoundingClientRect(), strip = tabStripEl.getBoundingClientRect();
    d.before = undefined; // nowhere
    if (!d.target && e.clientY <= header.bottom + 20 && e.clientX <= strip.right + 24) {
      const shown = visibleTabs();
      const next = shown.find((x) => { const r = x.stripEl.getBoundingClientRect(); return e.clientX < r.left + r.width / 2; });
      const last = shown[shown.length - 1];
      // behind the last one that is visible, not behind the ones that don't fit
      d.before = next || tabs[tabs.indexOf(last) + 1] || null;
      const at = next ? next.stripEl.getBoundingClientRect().left - 2 : last.stripEl.getBoundingClientRect().right;
      d.marker.style.left = at - header.left + "px";
    }
    d.marker.hidden = d.before === undefined;
  }

  function finishStripDrag(drop) {
    const d = stripDrag;
    stripDrag = null;
    d.ghost.remove();
    d.marker.remove();
    d.tab.stripEl.classList.remove("dragging");
    [$("btn-history"), $("btn-archive")].forEach((b) => b.classList.remove("drop-target", "drop-over"));
    setTimeout(() => { stripDragged = false; }, 0); // after the click
    if (drop && d.target && tabs.indexOf(d.tab) >= 0) requestTakeOut(d.tab, d.target);
    else if (drop && d.before !== undefined && d.before !== d.tab && tabs.indexOf(d.tab) >= 0) {
      tabs.splice(tabs.indexOf(d.tab), 1); // at once; the host confirms with tabs.state
      tabs.splice(d.before ? tabs.indexOf(d.before) : tabs.length, 0, d.tab);
      post("chat.move", { id: d.tab.id, before: d.before ? d.before.id : null });
    }
    renderTabStrip();
  }

  /** Right-click on a chat (or the menu key while it has the focus). */
  function openChatMenu(e, tab) {
    const r = tab.stripEl.getBoundingClientRect();
    const byKey = !e.clientX && !e.clientY;
    openContextMenu(byKey ? r.left : e.clientX, byKey ? r.bottom : e.clientY, [
      ["Rename…", () => { selectTab(tab); openRenameModal(); }],
      [tab.remoteMsg ? "Show remote control" : "Remote control", () => { if (!tab.remoteMsg || tab !== activeTab) onTabRemoteClick(tab); }],
      ["Move to the history", () => requestTakeOut(tab, "history")],
      ["Archive", () => requestTakeOut(tab, "archive")],
    ]);
    if (byKey) openOverlay.el.querySelector("button").focus();
  }

  /** host→web tabs.state: the tab list (strip order) and the active tab. */
  function applyTabsState(m) {
    const ids = (m.tabs || []).map((x) => x && x.id).filter(Boolean);
    if (!ids.length) return;
    ids.forEach((id) => { if (!tabById(id)) createTab(id); });
    tabs.slice().forEach((tab) => { if (ids.indexOf(tab.id) < 0) removeTab(tab); });
    tabs.sort((a, b) => ids.indexOf(a.id) - ids.indexOf(b.id));
    const target = tabById(m.activeId) || tabs[0];
    if (target !== activeTab) showTab(target);
    renderTabStrip();
    if (focusNextChat) { focusNextChat = false; focusComposer(); }
  }
  let focusNextChat = false; // a chat was asked for (new, history, archive) → type right away once it is there

  function removeTab(tab) {
    const i = tabs.indexOf(tab);
    if (i < 0) return;
    tabs.splice(i, 1);
    if (jumpPillRo) jumpPillRo.unobserve(tab.inner);
    tab.inner.remove();
    if (tab.stripEl) tab.stripEl.remove();
    if (tab === activeTab) {
      activeTab = null;
      if (tabs.length) showTab(tabs[Math.min(i, tabs.length - 1)]);
    }
  }

  /** A click on a tab: switch right away, the host follows. */
  function selectTab(tab) {
    if (!tab || tab === activeTab) return;
    showTab(tab);
    post("tab.select", { id: tab.id });
  }

  /** Puts `tab` on screen: the composer, scroll position and every bar swap over to it. */
  function showTab(tab) {
    const prev = activeTab;
    closeAllOverlays();
    closeSlashAutocomplete();
    closeAtAutocomplete();
    if (prev && prev !== tab && tabs.indexOf(prev) >= 0) {
      inTab(prev, () => {
        isNearBottom(); // takes a pending scroll into prev.atBottom
        prev.scrollTop = transcript.scrollTop;
        prev.composer = { text: input.value, selStart: input.selectionStart, selEnd: input.selectionEnd };
      });
      prev.inner.hidden = true;
    }
    activeTab = T = tab;
    tab.inner.hidden = false;
    tab.unseen = false;
    const c = tab.composer;
    tab.composer = null; // the active tab's composer is the input itself
    input.value = c ? c.text : "";
    if (c) { input.selectionStart = c.selStart; input.selectionEnd = c.selEnd; }
    renderTabChrome();
    if (tab.atBottom) scrollToBottom(true);
    else { transcript.scrollTop = lastScrollTop = tab.scrollTop; updateJumpPill(); }
    if (find.open) refreshFind(); // the bar stays and searches the chat now shown
  }

  /** Re-renders everything outside the transcript that shows the active tab. */
  function renderTabChrome() {
    updateTitle();
    updateModelModeLabel();
    renderStatusChrome();
    renderStage();
    renderContextMeter();
    renderTasksBanner();
    renderRunningAgents();
    renderBackgroundTasksChrome();
    renderTurnReview();
    renderAttachments();
    setPromptSuggestion(T.promptSuggestion);
    setQueued(T.queued);
    renderRemoteChrome();
    autoGrow();
    refreshSuggestionHint();
    updateSendEnabled();
    updateTurnLocks();
    renderTabStrip();
  }

  /** Moves a chat out of the strip, into the history or the archive. Asks first when something would be cut short. */
  function requestTakeOut(tab, where) {
    if (tab.remoteActive) {
      showNotify({ level: "warning", message: "End remote control first — this chat is still in use.", autoClose: 6000 });
      return;
    }
    const go = () => post(where === "archive" ? "chat.archive" : "chat.toHistory", { id: tab.id });
    const working = tab.status === "working" || tab.status === "waiting-permission";
    const name = "“" + (tab.title || "Untitled") + "”";
    const why = working ? "Claude is still working in " + name + ". This stops the turn."
      : tab.backgroundTasks.length ? "Agents or commands of " + name + " are still running in the background. This stops them."
      : tab.turnReview.files.length ? "The changed files of " + name + " are still waiting for review. The changes stay as they are."
      : hasDraft(tab) ? "The text you have not sent in " + name + " will be lost."
      : "";
    if (!why) { go(); return; }
    openConfirmModal({
      title: where === "archive" ? "Archive this chat?" : "Move this chat to the history?",
      message: why + " The chat itself is kept.",
      confirmLabel: working ? "Stop and move" : "Move",
      danger: working || tab.backgroundTasks.length > 0,
      onConfirm: go,
    });
  }

  /** The chat title lives in the tab strip now (was the header title). */
  function updateTitle() {
    renderTabStrip();
  }

  // Host-reported picker list (§3 `models.list`). Mutates MODELS in place — the popover reads it
  // on open, and the pill label resolves the current id through it. An empty/garbled list is
  // ignored so the built-in fallback above survives a failed CLI probe.
  function applyModelCatalog(models) {
    const clean = (Array.isArray(models) ? models : [])
      .filter((m) => m && typeof m.id === "string" && m.id)
      .map((m) => ({
        id: m.id,
        label: typeof m.label === "string" && m.label ? m.label : m.id,
        family: typeof m.family === "string" ? m.family : "other",
        primary: m.primary !== false,
      }));
    if (!clean.length) return;
    MODELS.length = 0;
    clean.forEach((m) => MODELS.push(m));
    updateModelModeLabel(); // the active model may now render under a different label
  }

  function updateModelModeLabel() {
    if (!isActiveTab()) return;
    const md = MODELS.find((x) => x.id === state.model);
    const modeLabel = state.planMode ? "Plan" : PERMISSION_LABELS[state.permissionMode] || "Ask";
    let full = (md ? md.label : state.model) + " · " + modeLabel;
    if (state.ultracode) full += " · Ultra";
    modelModeLabel.textContent = full;
    // Special looping effects on the pill — Ultracode wins over Max when both are on
    // (see .modelmode-btn.is-ultra / .is-max). is-max only set when Ultracode is off.
    const isMax = state.effort === "max";
    modelModeBtn.classList.toggle("is-ultra", state.ultracode);
    modelModeBtn.classList.toggle("is-max", isMax && !state.ultracode);
    // compact: show only model short label is handled by CSS truncation; provide model label
  }

  // -------------------------------------------------------------------------
  // Empty / sign-in state (§5.2)
  // -------------------------------------------------------------------------
  function renderEmptyOrSignin() {
    T.inner.innerHTML = "";
    T.curTurnDivider = null; T.curTurnFooter = null; T.footerChain = null; // transcript cleared → drop stale turn-footer refs
    clearRunningAgents(); // transcript cleared → drop any running-agents list
    if (!state.loggedIn) {
      const wrap = el("div", "signin-state");
      const noCli = state.account && state.account.noCli;
      wrap.appendChild(el("div", "msg-line", noCli ? "Claude Code CLI not found" : "Not signed in to Claude Code"));
      const btn = el("button", "signin-btn", noCli ? "Set the CLI path…" : "Sign in");
      btn.addEventListener("click", () => (noCli ? post("options.open", {}) : startLogin(false)));
      wrap.appendChild(btn);
      T.inner.appendChild(wrap);
      return;
    }
    const wrap = el("div", "empty-state");
    const wm = el("div", "wordmark");
    wm.appendChild(document.createTextNode("Code Astrogator"));
    wrap.appendChild(wm);
    wrap.appendChild(buildLogo());
    wrap.appendChild(el("div", "empty-todo", "// pre-flight check complete. where to, captain?"));
    T.inner.appendChild(wrap);
  }

  // Extension logo (astrogator robot); served from the WebUI folder (virtual host / file://).
  function buildLogo() {
    const img = document.createElement("img");
    img.setAttribute("class", "robot logo-img");
    img.setAttribute("src", "logo.png");
    img.setAttribute("width", "96");
    img.setAttribute("height", "96");
    img.setAttribute("alt", "");
    img.setAttribute("aria-hidden", "true");
    return img;
  }

  function clearEmptyState() {
    const es = T.inner.querySelector(".empty-state, .signin-state");
    if (es) es.remove();
  }

  // -------------------------------------------------------------------------
  // Message helpers
  // -------------------------------------------------------------------------
  function el(tag, cls, text) {
    const n = document.createElement(tag);
    if (cls) n.className = cls;
    if (text != null) {
      n.textContent = text;
      if (cls && (cls.includes("tool-summary") || cls.includes("perm-path") || cls.includes("chip-name") || cls.includes("att-name") || cls.includes("active-file-name") || cls.includes("hi-title") || cls.includes("hi-preview"))) {
        n.title = text;
      }
    }
    return n;
  }

  /** Date + time of a message for its hover tooltip (the OS locale's format, e.g. "23.11.2026, 14:35"). */
  function formatMsgTime(ts) {
    const d = ts == null || ts === "" ? new Date() : new Date(ts);
    if (isNaN(d.getTime())) return "";
    try { return d.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" }); }
    catch (e) { return d.toLocaleString(); }
  }

  // `ts`: when the message was written (stored/mirrored messages); absent for a live one = now
  function makeMsgRow(role, gutterGlyph, ts) {
    const row = el("div", "msg msg-" + role);
    const bubble = el("div", "msg-body");      // tinted card (bg/padding live here)
    const when = formatMsgTime(ts);
    if (when) bubble.title = when;
    // role glyph — now INSIDE the card; assistant uses the head logo instead of a glyph
    const g = el("div", "gutter");
    if (role === "assistant") {
      const av = document.createElement("img");
      av.setAttribute("class", "gutter-logo");
      av.setAttribute("src", "head.png");
      av.setAttribute("alt", "");
      av.setAttribute("aria-hidden", "true");
      av.setAttribute("draggable", "false");
      g.appendChild(av);
    } else {
      g.textContent = gutterGlyph || "";
    }
    const content = el("div", "msg-content");
    bubble.appendChild(g);
    bubble.appendChild(content);
    // the same time as a small label above the bubble — shown only with "Always show date and time" (:root.show-timestamps)
    if (when && role !== "system") row.appendChild(el("div", "msg-time", when));
    row.appendChild(bubble);
    return { row, body: content };
  }

  /// Adds the "Copy as Markdown" button to an assistant bubble. Copies the message's RAW markdown
  /// source (kept for this purpose — the rendered DOM can't be turned back into a table/code fence),
  /// so the result pastes straight back into a prompt. Appended as a THIRD flex child of .msg-body,
  /// not absolutely positioned: the bubble tint is a translucent rgba, so an overlay button would
  /// have prose bleeding through it, and as a flex child it can never cover the first line.
  /// `contentEl` is the .msg-content returned by makeMsgRow; the button goes on its parent so a
  /// re-render of the content (assistantEnd clears innerHTML) doesn't remove it.
  function addCopyMarkdownButton(contentEl, markdown) {
    const bubble = contentEl && contentEl.parentNode;
    if (!bubble || !markdown) return;
    const btn = el("button", "msg-copy-btn");
    btn.type = "button";
    btn.title = "Copy as Markdown";
    btn.setAttribute("aria-label", "Copy message as Markdown");
    btn.appendChild(iconCopy());
    let revert = 0;
    btn.addEventListener("click", (e) => {
      e.stopPropagation();
      copyText(markdown);
      btn.innerHTML = "";
      btn.appendChild(iconCheck());
      btn.classList.add("copied");
      btn.title = "Copied";
      clearTimeout(revert);
      revert = setTimeout(() => {
        btn.innerHTML = "";
        btn.appendChild(iconCopy());
        btn.classList.remove("copied");
        btn.title = "Copy as Markdown";
      }, 1200);
    });
    bubble.appendChild(btn);
  }

  function appendNode(node) {
    clearEmptyState();
    const atBottom = isNearBottom();
    T.inner.appendChild(node);
    if (isActiveTab()) stage.news();
    if (atBottom) scrollToBottom();
    else updateJumpPill();
    return node;
  }

  // -------------------------------------------------------------------------
  // User message
  // -------------------------------------------------------------------------
  function renderUserMessage(text, attachments, meta) {
    const { row, body } = makeMsgRow("user", "›");
    body.classList.add("md");
    body.appendChild(renderMarkdown(text, { user: true }));
    appendMsgAttachments(body, attachments);
    // Kept verbatim so a conversation rewind can put this prompt back into the composer.
    row.dataset.prompt = text || "";
    if (meta && meta.rewound) row.classList.add("rewound");
    T.lastUserRow = row;                                  // receives checkpoint.created
    if (meta && meta.checkpointSha) attachRewindButton(row, meta.checkpointSha);
    appendNode(row);
    return row;
  }

  // Attachment previews: an attachment whose file still exists AND is an image or text file gets an
  // expandable inline preview. Default open-state follows verbosity (see attDefaultOpen). A file that
  // no longer exists (host sets exists:false on history load), is not previewable, or turns out
  // unreadable renders as a plain, non-expandable name chip — the pre-preview behaviour.
  const ATT_IMAGE_EXTS = ["png", "jpg", "jpeg", "gif", "bmp", "webp", "svg", "ico", "apng", "avif"];
  const ATT_TEXT_EXTS = ["txt", "md", "markdown", "json", "xml", "yaml", "yml", "toml", "ini", "cfg",
    "config", "csv", "tsv", "log", "cs", "js", "mjs", "cjs", "ts", "jsx", "tsx", "html", "htm", "css",
    "scss", "less", "py", "java", "kt", "c", "h", "cpp", "hpp", "cc", "go", "rs", "rb", "php", "sh",
    "bat", "ps1", "psm1", "sql", "gradle", "properties", "editorconfig", "gitignore", "gitattributes",
    "env", "sln", "csproj", "props", "targets", "razor", "cshtml", "vue", "svelte", "swift", "lua",
    "pl", "dart", "scala", "groovy"];
  function attExt(name) {
    const s = String(name || "").replace(/[#:]l?\d[\d-]*$/i, ""); // drop a trailing :12-20 / #L12 suffix
    const m = /\.([a-z0-9]+)$/i.exec(s);
    return m ? m[1].toLowerCase() : "";
  }
  function attKind(name) {
    const e = attExt(name);
    if (ATT_IMAGE_EXTS.indexOf(e) !== -1) return "image";
    if (ATT_TEXT_EXTS.indexOf(e) !== -1) return "text";
    return "";
  }
  /** Default expand state by verbosity: compact → none, normal → images only, detailed → all. */
  function attDefaultOpen(kind) {
    if (state.verbosity === "detailed") return true;
    if (state.verbosity === "normal") return kind === "image";
    return false; // compact
  }
  let attPreviewSeq = 0;
  const attPreviewReg = {}; // token → { item, kind, previewEl }

  // Renders attached-file chips below a user message (shared by live + historic).
  // Each attachment is { name, path, exists? } (or a bare string name).
  function appendMsgAttachments(body, attachments) {
    if (!attachments || !attachments.length) return;
    const ch = el("div", "msg-attachments");
    attachments.forEach((a) => {
      const name = (a && (a.name || a.path)) || a;
      if (!name) return;
      const path = a && a.path;
      const kind = path ? attKind(name) : "";
      const exists = !a || a.exists !== false; // live send omits `exists` → assume the file is present
      const canPreview = !!path && kind !== "" && exists;

      const item = el("div", "att-item" + (canPreview ? " att-expandable att-" + kind : ""));
      const chip = el("span", "att-chip" + (canPreview ? " att-toggle" : ""));
      if (canPreview) chip.appendChild(el("span", "att-chev", "▸"));
      chip.appendChild(iconFile());
      const nameEl = el("span", "att-name", String(name));
      // el() defaults the att-name title to the name text — show the full path on hover instead.
      if (path) { nameEl.title = String(path); chip.title = String(path); }
      chip.appendChild(nameEl);
      // Open button right of the name — only when the file is present on disk (a missing file would
      // just produce a "File not found" banner). Its click stopPropagation()s so it never toggles
      // the preview. Non-previewable-but-present files (e.g. a .dll) still get an open button.
      if (path && exists) {
        const openBtn = openFileButton(String(path));
        if (openBtn) chip.appendChild(openBtn);
      }
      item.appendChild(chip);

      if (canPreview) {
        const preview = el("div", "att-preview");
        preview.appendChild(el("div", "att-preview-loading", "Loading preview…"));
        item.appendChild(preview);
        item.dataset.kind = kind;
        let loaded = false;
        function ensureLoaded() {
          if (loaded) return;
          loaded = true;
          item.classList.add("att-loading"); // cleared by attPreviewLoaded (row fit waits for it)
          const token = "attp-" + (++attPreviewSeq);
          attPreviewReg[token] = { item: item, kind: kind, previewEl: preview };
          post("attachment.preview", { path: String(path), token: token });
        }
        // exposed on the node so applyVerbosity() can re-apply the default state (and lazy-load)
        item.attSetOpen = function (open) {
          item.classList.toggle("expanded", open);
          if (open) ensureLoaded();
        };
        chip.addEventListener("click", function () {
          ch.dataset.userToggled = "1"; // the row fit never overrides a choice made by hand
          item.attSetOpen(!item.classList.contains("expanded"));
        });
        if (attDefaultOpen(kind)) item.attSetOpen(true);
      }
      ch.appendChild(item);
    });
    body.appendChild(ch);
    startAttachmentFit(ch);
  }

  // Attachments sit side by side where they fit (wrapping rows). A group that needs more than
  // ATT_MAX_ROWS rows with its default previews open starts fully collapsed. The preview sizes are only
  // known once loaded, so the group is measured then — invisible meanwhile so it doesn't visibly jump.
  const ATT_MAX_ROWS = 2;
  function startAttachmentFit(group) {
    clearTimeout(group.attFitTimer);
    group.dataset.fitDone = "";
    if (!group.querySelector(":scope > .att-item.expanded")) { // nothing open → nothing to fit
      group.dataset.fitDone = "1";
      group.classList.remove("att-fitting");
      return;
    }
    group.classList.add("att-fitting");
    group.attFitTimer = setTimeout(() => fitAttachmentGroup(group, true), 2500); // a preview that never answers
    requestAnimationFrame(() => fitAttachmentGroup(group, false));
  }
  function fitAttachmentGroup(group, force) {
    if (group.dataset.fitDone === "1") return;
    if (!force && group.querySelector(":scope > .att-item.expanded.att-loading")) return; // wait for the rest
    group.dataset.fitDone = "1";
    clearTimeout(group.attFitTimer);
    if (group.dataset.userToggled !== "1" && attRowCount(group) > ATT_MAX_ROWS) {
      group.querySelectorAll(":scope > .att-item").forEach((it) => {
        if (typeof it.attSetOpen === "function") it.attSetOpen(false);
      });
    }
    group.classList.remove("att-fitting");
  }
  function attRowCount(group) {
    const tops = new Set();
    group.querySelectorAll(":scope > .att-item").forEach((it) => tops.add(Math.round(it.offsetTop)));
    return tops.size;
  }
  // A preview finished (image decoded, text filled, or downgraded) → the group may be ready to measure.
  function attPreviewLoaded(item) {
    item.classList.remove("att-loading");
    const group = item.parentNode;
    if (group && group.classList && group.classList.contains("att-fitting"))
      requestAnimationFrame(() => fitAttachmentGroup(group, false));
  }

  // host→web reply to an attachment.preview request: fill (or downgrade) the matching chip.
  function onAttachmentPreview(m) {
    const reg = attPreviewReg[m.token];
    if (!reg) return;
    delete attPreviewReg[m.token];
    if (reg.onResult) return reg.onResult(m); // a show_image card (not an attachment chip)
    const item = reg.item, previewEl = reg.previewEl;
    previewEl.innerHTML = "";
    if (!m.ok) {
      // file gone / unreadable / not previewable → downgrade to a plain name-only chip
      item.classList.remove("att-expandable", "expanded", "att-image", "att-text");
      item.attSetOpen = null;
      const chip = item.querySelector(".att-chip");
      if (chip) {
        // clone to drop the click listener, then strip the chevron + toggle affordance.
        // Also drop the open button: the file is gone/unreadable (m.ok === false), and cloneNode
        // wouldn't carry its click listener anyway.
        const clone = chip.cloneNode(true);
        clone.classList.remove("att-toggle");
        const chev = clone.querySelector(".att-chev");
        if (chev) chev.remove();
        const deadOpen = clone.querySelector(".open-file-btn");
        if (deadOpen) deadOpen.remove();
        chip.parentNode.replaceChild(clone, chip);
      }
      previewEl.remove();
      attPreviewLoaded(item);
      return;
    }
    if (m.kind === "image") {
      const img = el("img", "att-img");
      img.alt = "";
      img.onload = img.onerror = () => attPreviewLoaded(item); // its size counts for the row fit
      img.src = m.dataUri;
      // Click → lightbox. The inline preview is capped at 320px high, which is too small to judge a
      // screenshot; the overlay shows it big and zoomable without leaving the chat.
      const nameEl = item.querySelector(".att-name");
      const imgName = nameEl ? nameEl.textContent : "";
      img.title = "Click to enlarge";
      img.addEventListener("click", () => openImageLightbox(m.dataUri, imgName));
      previewEl.appendChild(img);
    } else {
      const pre = el("pre", "att-pre");
      pre.textContent = m.text || "";
      previewEl.appendChild(pre);
      if (m.truncated) previewEl.appendChild(el("div", "att-trunc", "… preview truncated"));
      attPreviewLoaded(item);
    }
  }

  // -------------------------------------------------------------------------
  // Assistant streaming (§5.2, §9)
  // -------------------------------------------------------------------------
  function assistantStart(id) {
    const { row, body } = makeMsgRow("assistant", "✳");
    const stream = el("div", "streaming-text");
    const textNode = document.createTextNode("");
    stream.appendChild(textNode);
    const caret = el("span", "caret");
    stream.appendChild(caret);
    body.appendChild(stream);
    state.activeAssistant = { id, textNode, accText: "", el: body, caret };
    appendNode(row);
  }

  function assistantDelta(id, text) {
    const a = state.activeAssistant;
    if (!a || a.id !== id) return;
    const atBottom = isNearBottom();        // capture BEFORE the text grows the height
    a.accText += text || "";
    a.textNode.nodeValue = a.accText;       // append to existing text node, no re-layout of markdown
    if (atBottom) scrollToBottom();
  }

  function assistantEnd(id) {
    const a = state.activeAssistant;
    if (!a || a.id !== id) return;
    const atBottom = isNearBottom();        // capture BEFORE the markdown re-render changes height
    if (a.caret && a.caret.parentNode) a.caret.remove();
    // final markdown render — keep the raw source for the copy button before activeAssistant is dropped
    const md = a.accText;
    a.el.innerHTML = "";
    a.el.classList.add("md");
    a.el.appendChild(renderMarkdown(md));
    addCopyMarkdownButton(a.el, md);
    state.activeAssistant = null;
    if (atBottom) scrollToBottom();
  }

  /** The turn is over but the streaming answer never got its assistant.end (Stop / error): render it. */
  function finalizeActiveAssistant() {
    const a = state.activeAssistant;
    if (a) assistantEnd(a.id);
  }

  // -------------------------------------------------------------------------
  // System notes (display option "C" — dim one-liners)
  // -------------------------------------------------------------------------
  function systemNote(m) {
    appendNode(el("div", "sys-note", m.text || ""));
  }

  // -------------------------------------------------------------------------
  // Thinking (decision #13, revised): the print-mode CLI redacts thinking text
  // (empty deltas, only estimated_tokens) — so the default is a TRANSIENT dim
  // "✻ Thinking…" line that disappears on thinking.end. Only if real text ever
  // arrives does it upgrade to a collapsible card worth expanding.
  // -------------------------------------------------------------------------
  function thinkingStart(id) {
    const line = el("div", "sys-note thinking-line", "✻ Thinking…");
    line.dataset.thinkingId = id;
    state.activeThinking = { id, line, card: null, textNode: null, status: null, text: "", est: 0 };
    appendNode(line);
  }

  function thinkingDelta(id, text, estimatedTokens) {
    const t = state.activeThinking;
    if (!t || t.id !== id) return;
    // print-mode CLI redacts thinking text (empty deltas) → keep the plain "✻ Thinking…" line,
    // no token counter. Only real streamed text upgrades to a card.
    if (!text) return;
    const atBottom = isNearBottom();
    t.text += text;
    if (!t.card) upgradeThinkingToCard(t);
    t.textNode.nodeValue = t.text;
    const summary = t.card.querySelector(".tool-summary");
    if (summary) {
      const summaryText = t.text.split("\n")[0].slice(0, 120);
      summary.textContent = summaryText;
      summary.title = summaryText;
    }
    if (atBottom) scrollToBottom();
  }

  function thinkingEnd(id) {
    const t = state.activeThinking;
    if (!t || t.id !== id) return;
    if (t.card) {
      t.status.innerHTML = "";
      t.status.appendChild(iconCheck());
    } else if (t.line) {
      t.line.remove(); // nothing to keep — purely transient feedback
    }
    state.activeThinking = null;
  }

  /**
   * Drop an orphaned "✻ Thinking…" item when the turn ends without a thinking.end —
   * e.g. the user hit Stop (the interrupted CLI emits no thinking.end). The transient
   * line is removed (nothing to keep); a card (real streamed text) just loses its spinner.
   * No-op on normal turns, where thinking.end already cleared state.activeThinking.
   */
  function finalizeActiveThinking() {
    const t = state.activeThinking;
    if (!t) return;
    if (t.card) {
      if (t.status) t.status.innerHTML = ""; // stop the spinner; the partial text stays
    } else if (t.line) {
      t.line.remove();
    }
    state.activeThinking = null;
  }

  /** Swaps the transient line for a collapsible card once real text streams in. */
  function upgradeThinkingToCard(t) {
    const collapsed = state.verbosity !== "detailed";
    const card = el("div", "thinking-card" + (collapsed ? " collapsed" : ""));
    card.dataset.thinkingId = t.id;
    const head = el("div", "tool-head");
    head.appendChild(el("span", "thinking-glyph", "✻"));
    head.appendChild(el("span", "tool-name", "Thinking"));
    head.appendChild(el("span", "tool-summary", ""));
    const status = el("span", "tool-status");
    status.appendChild(el("span", "spinner"));
    head.appendChild(status);
    card.appendChild(head);
    const body = el("div", "thinking-body");
    const textNode = document.createTextNode("");
    body.appendChild(textNode);
    card.appendChild(body);
    head.addEventListener("click", () => card.classList.toggle("collapsed"));
    t.line.replaceWith(card);
    t.line = null;
    t.card = card;
    t.textNode = textNode;
    t.status = status;
  }

  // -------------------------------------------------------------------------
  // Tool cards (+ special renderers: Task agents, TodoWrite, ExitPlanMode)
  // -------------------------------------------------------------------------
  function toolUse(m) {
    if (m.name === "TodoWrite") return todoCard(m);
    if (m.name === "ExitPlanMode" || m.name === "exit_plan_mode") return planCard(m);
    if (isShowTool(m.name)) {
      if (m.id != null && T.inner.querySelector('.show-card[data-tool-id="' + cssEscape(m.id) + '"]')) return;
      appendNode(showCard(m.id, m.name, m.input, null));
      return;
    }
    // Mirror Task* calls into the tasks banner (still rendered as a normal tool card below).
    trackTaskTool(m.name, m.id, m.input);
    // AskUserQuestion: render a normal tool card here; when the permission hook fires
    // (question.request) it replaces this card with the interactive question card — same
    // tool_use_id, same pattern as the permission flow. (Bypass mode has no hook → the
    // tool card just resolves to the CLI's "did not answer".)
    //
    // Race guard: the permission/question hook (HTTP MCP server) and this tool.use (ndjson stdout)
    // are independent channels and can arrive in EITHER order. When the question/permission card
    // lands first, building a tool card here would leave a duplicate that the hook can't remove —
    // and for AskUserQuestion the answer is delivered as an MCP *deny* (with the answer as the
    // message), so the CLI's tool_result is is_error → that orphaned card rendered as "failed"
    // even though the answer was accepted. If an interactive card for this id already exists, it
    // already represents the call → skip the tool card. (The forward order is handled by
    // permissionRequest/questionRequest removing the tool card.)
    if (m.id != null && T.inner.querySelector(
        '.q-card[data-request-id="' + cssEscape(m.id) + '"], .perm-card[data-request-id="' + cssEscape(m.id) + '"]'))
      return;

    const isAgent = m.name === "Task" || m.name === "Agent"; // decision #14
    const card = el("div", "tool-card" + collapsedInit() + (isAgent ? " agent-card" : ""));
    card.dataset.toolId = m.id;
    card.dataset.toolName = m.name || "";
    const head = el("div", "tool-head");
    head.appendChild(toolIcon(m.name));
    head.appendChild(el("span", "tool-name", isAgent ? "Agent" : m.name || "Tool"));
    const mcp = isMcpTool(m.name);
    const headLabel = isAgent && m.input && m.input.description
      ? m.input.description
      : toolHeadLabel(m.name, m.input); // file/lines for Read, command for Bash, …
    const summaryEl = el("span", "tool-summary", headLabel || (mcp ? "" : "running…"));
    if (headLabel) summaryEl.title = toolHeadTitle(m.name, m.input, headLabel);
    head.appendChild(summaryEl);
    if (headLabel || mcp) card.dataset.headLabel = "1"; // keep it; don't let tool.result overwrite
    const openBtn = openFileButton(cardFilePath(m.name, m.input, m.diff));
    if (openBtn) head.appendChild(openBtn);
    appendToolHeadMeta(head, m.name, m.input); // timeout / background / Grep filters
    const status = el("span", "tool-status");
    status.appendChild(el("span", "spinner"));
    head.appendChild(status);
    card.appendChild(head);
    const bodyWrap = el("div", "tool-body");
    fillToolBody(bodyWrap, m.name, m.input);
    card.appendChild(bodyWrap);
    head.addEventListener("click", () => card.classList.toggle("collapsed"));
    appendNode(card);
    if (isAgent) agentStart(m.id, headLabel || "Agent"); // add to the live running-agents list
  }

  /** TodoWrite as a checklist card (decision #15) — open by default, head collapses. */
  function todoCard(m) {
    const card = el("div", "tool-card todo-card");
    card.dataset.toolId = m.id;
    const head = el("div", "tool-head");
    head.appendChild(toolIcon(m.name));
    head.appendChild(el("span", "tool-name", "Todos"));
    head.appendChild(el("span", "tool-summary", ""));
    const status = el("span", "tool-status");
    status.appendChild(el("span", "spinner"));
    head.appendChild(status);
    card.appendChild(head);
    const list = el("div", "tool-body todo-list");
    const todos = (m.input && m.input.todos) || [];
    let done = 0;
    todos.forEach((t) => {
      const st = t.status || "pending";
      if (st === "completed") done++;
      const row = el("div", "todo-item " + st);
      row.appendChild(el("span", "todo-mark", st === "completed" ? "☑" : st === "in_progress" ? "◐" : "☐"));
      row.appendChild(el("span", "todo-text", t.content || t.activeForm || ""));
      list.appendChild(row);
    });
    const summaryText = done + "/" + todos.length;
    const summaryEl = head.querySelector(".tool-summary");
    summaryEl.textContent = summaryText;
    summaryEl.title = summaryText;
    card.appendChild(list);
    head.addEventListener("click", () => card.classList.toggle("collapsed"));
    appendNode(card);
  }

  /** ExitPlanMode rendered as a full plan card with markdown (decision #18).
      Approval runs through the regular permission card once the MCP bridge lands. */
  function planCard(m) {
    // Reverse-order race: if the permission card for this plan already landed (it renders the
    // plan markdown itself), don't add a duplicate plan-card beside it.
    if (m.id != null && T.inner.querySelector('.perm-card[data-request-id="' + cssEscape(m.id) + '"]'))
      return;
    const card = el("div", "plan-card");
    card.dataset.toolId = m.id;
    const head = el("div", "perm-head");
    head.appendChild(el("span", "perm-tool", "Plan"));
    head.appendChild(el("span", "perm-path", "proposed plan"));
    card.appendChild(head);
    const body = el("div", "plan-body md");
    body.appendChild(renderMarkdown((m.input && m.input.plan) || ""));
    card.appendChild(body);
    appendNode(card);
  }

  // ───────── show_path / show_image (the model shows the user a path or an image) ─────────
  // Our own MCP tools (server "vsbridge", see Core/DisplayTools). The card is built from the tool_use
  // input; the tool result only says whether the path exists. It is not a tool card: it stays visible
  // in every verbosity (Compact hides finished tool cards) and is never collapsed.
  const SHOW_PATH_TOOL = "mcp__vsbridge__show_path";
  const SHOW_IMAGE_TOOL = "mcp__vsbridge__show_image";
  function isShowTool(name) { return name === SHOW_PATH_TOOL || name === SHOW_IMAGE_TOOL; }

  function pathParts(path) {
    const p = String(path || "").replace(/[\\/]+$/, "");
    const i = Math.max(p.lastIndexOf("\\"), p.lastIndexOf("/"));
    return { name: i >= 0 ? p.slice(i + 1) : p, dir: i >= 0 ? p.slice(0, i) : "" };
  }

  /** Builds the card. status: null while running (live), "ok"/"error"/"running" from the history. */
  function showCard(id, toolName, input, status, summary) {
    const isImage = toolName === SHOW_IMAGE_TOOL;
    const path = String((input && input.path) || "").trim();
    const caption = String((input && input.caption) || "").trim();
    const parts = pathParts(path);
    const card = el("div", "show-card" + (isImage ? " show-image" : " show-path"));
    if (id != null) card.dataset.toolId = id;
    card.dataset.path = path;
    card.showTab = T;

    const head = el("div", "show-head");
    const icon = el("span", "show-icon");
    // a folder can't be told apart before the result; no extension is the best first guess
    icon.appendChild(isImage ? iconImage() : (/\.[^.\\/]+$/.test(parts.name) ? iconFile() : iconFolder()));
    head.appendChild(icon);
    const nameEl = el("span", "show-name", parts.name || path);
    nameEl.title = path;
    head.appendChild(nameEl);
    // the CSS cuts a long folder from the left (direction: rtl); the LRM keeps the path's own order
    const dirEl = el("span", "show-dir", parts.dir ? "‎" + parts.dir + "‎" : "");
    dirEl.title = path;
    head.appendChild(dirEl);
    const actions = el("span", "show-actions");
    const open = el("button", "show-btn show-open", "Open");
    open.type = "button";
    open.addEventListener("click", () => post("path.open", { path: path }));
    const reveal = el("button", "show-btn show-reveal", "Show in Explorer");
    reveal.type = "button";
    reveal.title = "Select it in Windows Explorer";
    reveal.addEventListener("click", () => post("path.open", { path: path, reveal: true }));
    actions.appendChild(open);
    actions.appendChild(reveal);
    head.appendChild(actions);
    card.appendChild(head);

    if (isImage) card.appendChild(el("div", "show-img-wrap"));
    if (caption) card.appendChild(el("div", "show-caption", caption));
    if (!isImage) setShowPathKind(card, /\.[^.\\/]+$/.test(parts.name) ? "file" : "folder");

    if (status === "ok" || status === "error") applyShowResult(card, status, summary);
    else if (status != null && isImage) loadShowImage(card); // an older record without a result: just try
    return card;
  }

  function setShowPathKind(card, kind) {
    const open = card.querySelector(".show-open");
    const reveal = card.querySelector(".show-reveal");
    if (open) open.title = kind === "folder" ? "Open the folder in Windows Explorer" : "Open with its default program";
    // "Show in Explorer" next to "Open" adds nothing for a folder (Open already is Explorer)
    if (reveal) reveal.hidden = kind === "folder";
    if (!card.classList.contains("show-image")) {
      const icon = card.querySelector(".show-icon");
      if (icon) { icon.innerHTML = ""; icon.appendChild(kind === "folder" ? iconFolder() : iconFile()); }
    }
  }

  /** tool.result (live) or the recorded outcome (history). */
  function applyShowResult(card, status, summary) {
    card.classList.remove("show-ok", "show-err");
    if (status !== "ok") {
      card.classList.add("show-err");
      card.querySelectorAll(".show-btn").forEach((b) => { b.disabled = true; });
      const wrap = card.querySelector(".show-img-wrap");
      if (wrap) wrap.remove();
      let err = card.querySelector(".show-error");
      if (!err) { err = el("div", "show-error"); card.appendChild(err); }
      err.textContent = String(summary || "Could not show this path.").split("\n")[0];
      return;
    }
    card.classList.add("show-ok");
    // DisplayTools answers "…as a folder card…" / "…as a file card…" — the only place that knows for sure
    if (card.classList.contains("show-path") && summary)
      setShowPathKind(card, /as a folder card/.test(summary) ? "folder" : "file");
    if (card.classList.contains("show-image")) loadShowImage(card);
  }

  // The image comes as a data: URI over the attachment-preview channel (same size limit, 16 MB).
  function loadShowImage(card) {
    const wrap = card.querySelector(".show-img-wrap");
    if (!wrap || wrap.dataset.loading) return;
    wrap.dataset.loading = "1";
    wrap.appendChild(el("div", "show-img-loading", "Loading image…"));
    const token = "show-" + (++attPreviewSeq);
    attPreviewReg[token] = { onResult: (m) => showImageLoaded(card, wrap, m) };
    post("attachment.preview", { path: card.dataset.path, token: token });
  }

  function showImageLoaded(card, wrap, m) {
    wrap.innerHTML = "";
    if (!m.ok || m.kind !== "image") {
      wrap.appendChild(el("div", "show-img-missing",
        m.reason === "toolarge" ? "The image is too large to show (over 16 MB)." : "The image is no longer available."));
      return;
    }
    const tab = card.showTab || T;
    const wasAtBottom = inTab(tab, () => isNearBottom()); // the image grows the transcript once decoded
    const img = el("img", "show-img");
    img.alt = (card.querySelector(".show-caption") || {}).textContent || "";
    img.title = "Click to enlarge";
    const name = (card.querySelector(".show-name") || {}).textContent || "";
    img.addEventListener("click", () => openImageLightbox(m.dataUri, name));
    img.onload = () => { if (wasAtBottom) inTab(tab, () => scrollToBottom()); };
    img.src = m.dataUri;
    wrap.appendChild(img);
  }

  // ───────── Live console (tool.output) ─────────
  // A running Bash/PowerShell command streams its output here (host tails the CLI's task file).
  // The raw text is kept on the element and re-rendered on each chunk; only the tail is kept so a
  // chatty build can't grow the DOM without bound.
  const CONSOLE_MAX_CHARS = 60000;

  function toolOutput(m) {
    if (!m.id || (!m.text && !m.start)) return;
    const card = toolCardFor(m.id);
    // A late chunk after the result (host posts race) must not re-open a finished console.
    if (!card || isToolCardFinished(card)) return;
    ensureToolStopButton(card); // a live console = a running shell command the host can kill
    const con = ensureToolConsole(card);
    if (!con || !m.text) return; // `start`: the empty console (with its placeholder) is all we need
    con._raw = (con._raw || "") + m.text;
    if (con._raw.length > CONSOLE_MAX_CHARS) con._raw = con._raw.slice(-CONSOLE_MAX_CHARS);
    renderToolConsole(con, con._raw);
  }

  /** The card a running tool shows its output in: its tool card, or the permission card that replaced it. */
  function toolCardFor(id) {
    if (id == null) return null;
    const card = T.inner.querySelector('.tool-card[data-tool-id="' + cssEscape(id) + '"]');
    if (card) return card;
    const perm = T.inner.querySelector('.perm-card.decided[data-request-id="' + cssEscape(id) + '"]');
    return perm && !perm.classList.contains("rejected-by-user") && !perm.classList.contains("expired") ? perm : null;
  }
  const isPermCard = (card) => card.classList.contains("perm-card");
  const toolCardBody = (card) => card.querySelector(".tool-body") || card.querySelector(".perm-json") || card.querySelector(".perm-body");

  function ensureToolConsole(card) {
    let con = card.querySelector(".tool-console");
    if (con) return con;
    const body = toolCardBody(card);
    if (!body) return null;
    con = el("pre", "tool-console live");
    body.appendChild(con);
    return con;
  }

  // Finishes a live console in place with the tool result. Keeps whichever text is more complete —
  // the live tail can hold more than the (length-capped) result, the result wins when the live file
  // was missed or cut short. Returns false when the card has no console.
  function finishToolConsole(con, summary) {
    if (!con) return false;
    con.classList.remove("live");
    const live = consoleText(con._raw || "");
    const final = summary != null ? consoleText(summary) : "";
    renderToolConsole(con, final.length > live.length ? final : (con._raw || ""));
    return true;
  }

  function isToolCardFinished(card) {
    if (isPermCard(card)) return !card.classList.contains("approved") || card.classList.contains("applied") || card.classList.contains("failed");
    return card.classList.contains("tool-ok") || card.classList.contains("tool-err")
      || card.classList.contains("tool-stopped");
  }

  // ───────── Stop button for a running shell command ─────────
  // Sits in the card head while the live console runs. tool.stop makes the host kill just this
  // command's process tree; the CLI then reports it as failed (exit code 1) and the turn goes on —
  // handy when a command with a huge timeout has obviously already failed.
  function ensureToolStopButton(card) {
    if (card.querySelector(".tool-stop-btn")) return;
    const head = card.querySelector(".tool-head, .perm-head");
    const status = head && head.querySelector(".tool-status, .perm-status");
    if (!status) return;
    const btn = el("button", "tool-stop-btn");
    btn.type = "button";
    btn.title = "Stop this command";
    btn.setAttribute("aria-label", "Stop this command");
    btn.appendChild(iconStop());
    btn.addEventListener("click", (e) => {
      e.stopPropagation(); // don't toggle the card's collapse/expand
      if (btn.disabled) return;
      btn.disabled = true;
      btn.title = "Stopping…";
      card.dataset.stopRequested = "1";
      post("tool.stop", { id: card.dataset.toolId || card.dataset.requestId });
    });
    head.insertBefore(btn, status);
  }

  /** Host could not kill the command (already gone / process not found) — re-arm the button. */
  function toolStopFailed(m) {
    const card = toolCardFor(m.id);
    if (!card) return;
    delete card.dataset.stopRequested;
    const btn = card.querySelector(".tool-stop-btn");
    if (btn) { btn.disabled = false; btn.title = "Stop this command"; }
  }

  /** Marks a card as stopped: stop glyph instead of the spinner, console no longer live. */
  function markToolCardStopped(card) {
    const status = card.querySelector(".tool-status");
    if (status) { status.innerHTML = ""; status.appendChild(iconStopped()); }
    const btn = card.querySelector(".tool-stop-btn");
    if (btn) btn.remove();
    const con = card.querySelector(".tool-console");
    if (con) con.classList.remove("live");
    card.classList.remove("tool-ok", "tool-err");
    card.classList.add("tool-stopped");
    card.title = "Stopped";
  }

  // The turn is over (Stop / error / end) but a card never got its tool.result — e.g. the user
  // stopped the turn mid-command (the killed CLI sends nothing more). Without this the spinner and
  // "waiting for output…" would run forever.
  function finalizeRunningToolCards() {
    T.inner.querySelectorAll(".tool-card").forEach((card) => {
      if (isToolCardFinished(card) || !card.querySelector(".tool-status .spinner")) return;
      markToolCardStopped(card);
    });
    // likewise an approved permission card whose permission.result never came: the action can't still
    // be running once the turn is over — drop its spinner, keep the "Approved" badge
    T.inner.querySelectorAll(".perm-card .perm-spinner, .perm-card .tool-stop-btn").forEach((n) => n.remove());
    T.inner.querySelectorAll(".perm-card .tool-console.live").forEach((con) => con.classList.remove("live"));
  }

  // Sticks to the bottom while the user is at the bottom; leaves a scrolled-up view alone.
  function renderToolConsole(con, raw) {
    const atBottom = con.scrollHeight - con.scrollTop - con.clientHeight < 24;
    con.textContent = consoleText(raw);
    if (atBottom) con.scrollTop = con.scrollHeight;
  }

  // Terminal-ish cleanup: strip ANSI escape sequences (colours, cursor moves) and honour a bare
  // "\r" the way a console does — the text after it overwrites the line (progress bars, spinners).
  function consoleText(raw) {
    const plain = String(raw || "")
      .replace(/\x1b\[[0-9;?]*[ -\/]*[@-~]/g, "")
      .replace(/\x1b\][^\x07]*(\x07|\x1b\\)/g, "")
      .replace(/\r\n/g, "\n");
    if (plain.indexOf("\r") < 0) return plain;
    return plain.split("\n").map((line) => {
      const i = line.lastIndexOf("\r", line.length - 2); // a trailing "\r" alone keeps the line
      return i >= 0 ? line.slice(i + 1).replace(/\r$/, "") : line.replace(/\r$/, "");
    }).join("\n");
  }

  function toolResult(m) {
    reconcileTaskId(m.id, m.summary); // assign a TaskCreate its real "#N" id (no-op for other tools)
    agentEnd(m.id); // if this result is for a running Task agent, drop it from the live list
    const showEl = m.id != null && T.inner.querySelector('.show-card[data-tool-id="' + cssEscape(m.id) + '"]');
    if (showEl) return applyShowResult(showEl, m.status, m.summary);
    const card = toolCardFor(m.id);
    if (!card || card.classList.contains("tool-stopped")) return;
    const stopBtn = card.querySelector(".tool-stop-btn");
    if (stopBtn) stopBtn.remove();
    if (isPermCard(card)) { // its badge follows with permission.result
      if (!finishToolConsole(card.querySelector(".tool-console"), m.summary))
        appendPermOutput(card, m.summary, m.status !== "ok");
      return;
    }
    // Killed via the card's stop button: the CLI reports exit code 1 — show "stopped", not "failed",
    // but keep the output (finish the console below).
    if (card.dataset.stopRequested && m.status !== "ok") {
      markToolCardStopped(card);
      finishToolConsole(card.querySelector(".tool-console"), m.summary);
      return;
    }
    const status = card.querySelector(".tool-status");
    const summary = card.querySelector(".tool-summary");
    status.innerHTML = "";
    if (m.status === "ok") {
      status.appendChild(iconCheck());
    } else {
      status.appendChild(iconCross());
    }
    card.classList.remove("tool-ok", "tool-err");
    card.classList.add(m.status === "ok" ? "tool-ok" : "tool-err");
    if (card.classList.contains("todo-card")) return; // checklist keeps its n/m summary
    // A live console already shows the command's output: finish it in place instead of adding a
    // second copy below.
    if (finishToolConsole(card.querySelector(".tool-console"), m.summary)) return;
    if (m.summary != null) {
      // keep the input-derived title (Read filename, command, …); otherwise show the result's
      // first line. Long output always goes into the body behind "Show more" (decision #17).
      if (!card.dataset.headLabel) {
        const summaryText = m.summary.split("\n")[0].slice(0, 160);
        summary.textContent = summaryText;
        summary.title = summaryText;
      }
      appendToolOutput(card, card.dataset.toolName || "", m.summary, m.status !== "ok");
    }
  }

  /** The tool's output below its input in the card body (live result + history). Long output is
      clamped behind "Show more" (decision #17). */
  function appendToolOutput(card, name, summary, isError) {
    const text = String(summary || "");
    if (!text.trim()) return;
    const bodyWrap = toolCardBody(card);
    if (!bodyWrap || bodyWrap.querySelector(".tool-output")) return;
    // Edit/Write show their diff; the success line ("The file … has been updated") adds nothing
    if (!isError && bodyWrap.classList.contains("has-diff")) return;
    // a one-line result the head already shows (no input-derived label) needs no copy below
    if (!isPermCard(card) && !card.dataset.headLabel && text.indexOf("\n") < 0 && text.length <= 160) return;
    const out = el("pre", "tool-output" + (isError ? " is-error" : ""));
    out.textContent = text;
    bodyWrap.appendChild(out);
    if (text.length > 1200) {
      out.classList.add("clamped");
      const btn = el("button", "show-more", "Show more");
      btn.addEventListener("click", (e) => {
        e.stopPropagation();
        const clamped = out.classList.toggle("clamped");
        btn.textContent = clamped ? "Show more" : "Show less";
      });
      bodyWrap.appendChild(btn);
    }
  }

  /** The output of an approved tool in its permission card. A successful edit shows its diff and an approved plan
      itself — their success line adds nothing (same rule as the host's RecordPermissionOutput). */
  function appendPermOutput(card, summary, isError) {
    if (!isError && card.querySelector(".diff, .plan-body, .perm-editreview")) return;
    appendToolOutput(card, "", summary, isError);
  }

  // Short one-line preview of a tool's input for card headers (e.g. the Bash/PowerShell
  // command). Newlines/whitespace runs collapse to single spaces; truncated.
  function commandPreview(input) {
    if (!input) return "";
    const cmd = input.command || input.cmd || input.script || "";
    if (!cmd) return "";
    const s = String(cmd).replace(/\s+/g, " ").trim();
    return s.length > 160 ? s.slice(0, 160) + "…" : s;
  }
  // Header subtitle for a tool/permission card: file path if any, else the command preview.
  function cardHeadDetail(m) {
    return (m.diff && m.diff.path) || (m.input && m.input.file_path) || commandPreview(m.input) || "";
  }

  function baseName(p) {
    p = String(p || "");
    const i = Math.max(p.lastIndexOf("/"), p.lastIndexOf("\\"));
    return i >= 0 ? p.slice(i + 1) : p;
  }
  // MCP tools (mcp__<server>__<tool>) carry the full name in the tool-name span already, so
  // their header detail stays empty — no JSON-output "{" leaking into the title.
  function isMcpTool(name) { return (name || "").indexOf("mcp__") === 0; }
  // Descriptive tool-card title derived from the INPUT (not the output) — e.g. Read shows
  // "File.cs:120-170", Bash shows the command. "" → fall back to "running…" / result line.
  function toolHeadLabel(name, input) {
    if (!input) return "";
    switch (name) {
      case "Read":
      case "NotebookRead": {
        const f = baseName(input.file_path || input.notebook_path || input.path);
        if (!f) return "";
        const o = Number(input.offset) || 0, l = Number(input.limit) || 0;
        if (o > 0 && l > 0) return f + ":" + o + "-" + (o + l - 1);
        if (o > 0) return f + ":" + o + "+";
        return f;
      }
      case "Edit":
      case "Write":
      case "MultiEdit":
      case "NotebookEdit":
        return baseName(input.file_path || input.notebook_path || input.path);
      case "Grep": {
        const pat = input.pattern ? '"' + String(input.pattern).slice(0, 60) + '"' : "";
        const where = input.path ? " in " + baseName(input.path) : "";
        return (pat + where).trim(); // glob / type / -i go into badges (toolHeadMeta)
      }
      case "Glob": {
        const pat = input.pattern ? String(input.pattern).slice(0, 100) : "";
        return pat && input.path ? pat + " in " + baseName(input.path) : pat;
      }
      case "LS":
        return baseName(input.path);
      case "WebFetch":
        return input.url ? String(input.url).replace(/^https?:\/\//, "").slice(0, 120) : "";
      case "WebSearch":
      case "ToolSearch":
        return input.query ? String(input.query).slice(0, 120) : "";
      case "Skill":
        return input.skill ? String(input.skill) + (input.args ? " " + String(input.args).slice(0, 80) : "") : "";
      default:
        // Bash/PowerShell: the description the model wrote ("Show the branch and the changed files") reads
        // better than the raw command — the command itself is in the tooltip and the expanded body
        if (isShellTool(name) && input.description) return String(input.description).replace(/\s+/g, " ").trim();
        return commandPreview(input); // anything else with a command
    }
  }

  function isShellTool(name) { return name === "Bash" || name === "PowerShell"; }

  /** Small badges right of the head, before the status: a command's timeout / background run, Grep's
      filters. [{ text, title }] — empty for most tools. */
  function toolHeadMeta(name, input) {
    const out = [];
    if (!input) return out;
    if (isShellTool(name)) {
      if (input.run_in_background) out.push({ text: "background", title: "Runs in the background" });
      const t = Number(input.timeout);
      if (t > 0) out.push({ text: "⏱ " + formatTimeout(t), title: "Timeout: " + formatTimeout(t) });
    } else if (name === "Grep") {
      if (input.glob) out.push({ text: String(input.glob), title: "Files matching " + input.glob });
      if (input.type) out.push({ text: "type " + input.type, title: "File type " + input.type });
      if (input["-i"]) out.push({ text: "-i", title: "Case insensitive" });
      if (input.multiline) out.push({ text: "multiline", title: "Patterns may span lines" });
    }
    return out;
  }

  // 600000 → "10m", 90000 → "1m 30s", 45000 → "45s"
  function formatTimeout(ms) {
    const s = Math.round(ms / 1000);
    if (s < 60) return s + "s";
    const m = Math.floor(s / 60), r = s % 60;
    if (m < 60) return r ? m + "m " + r + "s" : m + "m";
    const h = Math.floor(m / 60), rm = m % 60;
    return rm ? h + "h " + rm + "m" : h + "h";
  }

  function appendToolHeadMeta(head, name, input) {
    toolHeadMeta(name, input).forEach((b) => {
      const chip = el("span", "tool-meta", b.text);
      chip.title = b.title || b.text;
      head.appendChild(chip);
    });
  }

  /** Tooltip of the head summary: the full command for shells (the head shows the description). */
  function toolHeadTitle(name, input, label) {
    if (input && isShellTool(name) && input.command) return String(input.command);
    return label || "";
  }

  // The concrete file/folder a card refers to (or a diff card's path), or "" when the tool
  // isn't file-based. Used to offer an "open in VS / reveal in Explorer" button.
  // `file_path`/`notebook_path` are unambiguous file fields, honored for any tool. A bare
  // `path` is only treated as a local filesystem target for the actual file/folder tools:
  // command tools (Bash/PowerShell) carry `command` not `path`, and other tools (MCP, web…)
  // may use `path` for non-local things, so we don't offer a button for those.
  function cardFilePath(name, input, diff) {
    if (diff && diff.path) return diff.path;
    if (!input) return "";
    if (input.file_path) return input.file_path;
    if (input.notebook_path) return input.notebook_path;
    switch (name) {
      case "Grep":
      case "Glob":
      case "LS":
      case "Read":
      case "NotebookRead":
        return input.path || "";
      default:
        return "";
    }
  }

  /** What a click on a file does, for tooltips. */
  function openInLabel() { return hasEditor ? "Open in " + hostName : "Open in your editor"; }

  // Small icon button that opens `path` in the editor (host handles editor.openFile).
  // Returns null when there is no path, so callers can append the result unconditionally.
  function openFileButton(path) {
    if (!path) return null;
    const btn = el("button", "open-file-btn");
    btn.type = "button";
    btn.title = openInLabel();
    btn.setAttribute("aria-label", btn.title);
    btn.appendChild(svg('<path d="M14 4h6v6M20 4l-9 9M18 13v5a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h5"/>', { width: 13, height: 13 }));
    btn.addEventListener("click", (e) => {
      e.stopPropagation(); // don't toggle the card's collapse/expand
      post("editor.openFile", { path: path });
    });
    return btn;
  }

  // -------------------------------------------------------------------------
  // Permission / diff card (§5.2)
  // -------------------------------------------------------------------------
  function permissionRequest(m) {
    // the tool.use card was already shown (CLI emits it before the permission prompt) —
    // the permission card represents the same call, so drop the redundant tool card.
    // ExitPlanMode renders as a .plan-card (not .tool-card); catch both so the markdown
    // plan isn't left behind as a duplicate beside the permission card.
    const existingTool = T.inner.querySelector(
      '.tool-card[data-tool-id="' + cssEscape(m.requestId) + '"], .plan-card[data-tool-id="' + cssEscape(m.requestId) + '"]');
    if (existingTool) existingTool.remove();
    // guard against a second permission.request for the same tool_use_id. This happens when the
    // user switches the permission mode mid-turn: the host pre-renders an auto-approved card while
    // the still-running process (launched in the old mode) also fires the real permission hook.
    // The latest request wins — drop the earlier perm-card so we never leave an orphaned card with
    // live Approve/Reject buttons that setPermCardState/applyPermissionResult (first-match) miss.
    const existingPerm = T.inner.querySelector('.perm-card[data-request-id="' + cssEscape(m.requestId) + '"]');
    if (existingPerm) existingPerm.remove();

    // auto-approved = pre-decided, nothing to answer (Compact hides it like a finished tool card)
    const card = el("div", "perm-card" + (m.autoApproved ? " auto-approved" : ""));
    card.dataset.requestId = m.requestId;
    const head = el("div", "perm-head");
    head.appendChild(toolIcon(m.toolName)); // same icon set as tool cards (pencil for Edit/Write)
    head.appendChild(el("span", "perm-tool", m.toolName || "Permission"));
    head.appendChild(el("span", "perm-path", cardHeadDetail(m)));
    const permOpenBtn = openFileButton(cardFilePath(m.toolName, m.input, m.diff));
    if (permOpenBtn) head.appendChild(permOpenBtn);
    head.appendChild(el("span", "perm-status")); // filled in once decided/expired
    card.appendChild(head);

    // edit-review mode (toggle on + a file edit): the diff is reviewed in the editor, not here.
    const editInEditor = !!m.editInEditor && !m.autoApproved;

    const body = el("div", "perm-body"); // collapses after a decision
    if (editInEditor) {
      const n = m.hunkCount || 0;
      const label = n > 0
        ? (n === 1 ? "1 change to review in the editor" : n + " changes to review in the editor")
        : "Review this edit in the editor";
      body.appendChild(el("div", "perm-editreview", label));
    } else if (m.diff && (m.diff.oldText != null || m.diff.newText != null)) {
      body.appendChild(buildDiff(m.diff.oldText || "", m.diff.newText || "", m.diff.startLine || 1));
    } else if ((m.toolName === "ExitPlanMode" || m.toolName === "exit_plan_mode") && m.input && m.input.plan) {
      // ExitPlanMode: render the plan as markdown (same as planCard) rather than raw JSON,
      // so the approval card shows the readable plan — no separate plan-card duplicate.
      const planBody = el("div", "plan-body md");
      planBody.appendChild(renderMarkdown(m.input.plan));
      body.appendChild(planBody);
    } else {
      body.appendChild(permInputBody(m.toolName, m.input));
    }
    card.appendChild(body);

    // auto-approved edits (acceptEdits/bypass): no decision needed — skip the buttons and
    // render the card pre-decided as "approved" (tool.result then upgrades it to "applied")
    if (editInEditor) {
      const actions = el("div", "perm-actions");
      // "Accept all" applies the full edit without opening the editor — a plain allow, which the
      // host echoes back as the original input (= every hunk accepted).
      const acceptAll = el("button", "btn-approve", "Accept all");
      acceptAll.title = "Apply every change without opening the editor";
      acceptAll.dataset.key = "a";
      acceptAll.addEventListener("click", () => decidePermission(m.requestId, "allow"));
      const open = el("button", "btn-secondary", "Open in editor");
      open.title = "Open the file and accept/reject each change inline";
      open.dataset.key = "o";
      open.addEventListener("click", () => post("editReview.open", { requestId: m.requestId }));
      const reject = el("button", "btn-reject", "Reject all");
      reject.dataset.key = "r";
      reject.addEventListener("click", () => decidePermission(m.requestId, "deny"));
      actions.appendChild(acceptAll);
      actions.appendChild(open);
      actions.appendChild(reject);
      actions.appendChild(rejectReasonButton(m.requestId));
      card.appendChild(actions);
    } else if (!m.autoApproved) {
      const actions = el("div", "perm-actions");
      const approve = el("button", "btn-approve", "Approve");
      approve.dataset.key = "a";
      const reject = el("button", "btn-reject", "Reject");
      reject.dataset.key = "r";
      approve.addEventListener("click", () => decidePermission(m.requestId, "allow"));
      reject.addEventListener("click", () => decidePermission(m.requestId, "deny"));
      actions.appendChild(approve);
      // "Always": opens a popover to review/edit the patterns, then approve + persist them
      if (m.canApproveAlways) {
        const always = el("button", "btn-always", "Always");
        always.title = "Approve and auto-approve this command/tool from now on";
        always.dataset.key = "A";
        always.addEventListener("click", () => openApprovePopover(always, m.requestId, m.approveAlwaysSuggestions || []));
        actions.appendChild(always);
      }
      actions.appendChild(reject);
      actions.appendChild(rejectReasonButton(m.requestId));
      card.appendChild(actions);
    }

    // once decided/expired the head toggles the (now read-only) diff back open
    head.addEventListener("click", () => {
      if (card.classList.contains("decided") || card.classList.contains("expired"))
        card.classList.toggle("expanded");
    });

    if (m.autoApproved) {
      appendNode(card);
      setPermCardState(m.requestId, "approved");
    } else {
      // flip status first (removes the working rocket) so the final scroll measures the
      // real bottom — then insert the card and pin to it
      state.pendingPermissions.add(m.requestId);
      applyStatus("waiting-permission");
      updateSendEnabled();
      appendNode(card);
    }
  }

  // "Reject…": reject and tell Claude why, so it corrects course instead of guessing (or trying the same again).
  function rejectReasonButton(requestId) {
    const btn = el("button", "btn-reject btn-reject-why");
    btn.dataset.key = "w";
    btn.title = "Reject and tell Claude why";
    btn.setAttribute("aria-label", btn.title);
    btn.appendChild(svg('<path d="M21 12a8 8 0 0 1-8 8H4l2.2-2.9A8 8 0 1 1 21 12zM9 10h8M9 14h5"/>', { width: 14, height: 14 }));
    btn.addEventListener("click", () => {
      const card = btn.closest(".perm-card");
      const pop = el("div", "popover approve-pop");
      pop.appendChild(el("div", "approve-pop-title", "Reject and tell Claude why"));
      const box = document.createElement("textarea");
      box.className = "approve-row-input reject-why-input";
      box.rows = 3;
      box.maxLength = 4000;
      box.placeholder = "What should Claude do instead?";
      box.setAttribute("aria-label", "Reason");
      pop.appendChild(box);
      const acts = el("div", "approve-pop-actions");
      const cancel = el("button", "btn-secondary", "Cancel");
      const send = el("button", "btn-reject", "Reject");
      const submit = () => { closeAllOverlays(); decidePermission(requestId, "deny", box.value.trim()); };
      cancel.addEventListener("click", () => closeAllOverlays());
      send.addEventListener("click", submit);
      box.addEventListener("keydown", (e) => {
        if (e.key !== "Enter" || e.shiftKey || e.isComposing) return;
        e.preventDefault();
        submit();
      });
      acts.appendChild(cancel);
      acts.appendChild(send);
      pop.appendChild(acts);
      openPopover(btn, pop, { align: "start", side: "top", matchWidthEl: card, hAnchorEl: card });
      setTimeout(() => box.focus(), 0);
    });
    return btn;
  }

  // "Always" → editable popover: review/edit the patterns to add, then approve + persist.
  // Patterns show in an editable list (one row each, like the settings window). The popover is
  // sized to the card. Cancel leaves the card pending.
  function openApprovePopover(anchorBtn, requestId, suggestions) {
    const card = anchorBtn.closest(".perm-card");
    const list = (suggestions && suggestions.length) ? suggestions.slice() : [""];
    const pop = el("div", "popover approve-pop");
    pop.appendChild(el("div", "approve-pop-title", "Auto-approve patterns to add"));

    const rows = el("div", "approve-list");
    const warning = el("div", "approve-pop-warn");
    warning.setAttribute("role", "status");
    // The host knows which patterns approve any code (`bash -c *`); it answers with patterns.checked.
    const values = () => Array.prototype.map.call(rows.querySelectorAll(".approve-row-input"), (i) => i.value.trim())
      .filter(Boolean);
    const check = () => post("patterns.check", { patterns: values() });
    let checkTimer = 0;
    const checkSoon = () => { clearTimeout(checkTimer); checkTimer = setTimeout(() => { if (pop.isConnected) check(); }, 150); };
    pop.addEventListener("patternschecked", (e) => {
      const known = values();
      const warnings = e.detail.filter((w) => known.indexOf(w.pattern) >= 0);
      warning.textContent = "";
      rows.querySelectorAll(".approve-row-input").forEach((i) =>
        i.classList.toggle("broad", warnings.some((w) => w.pattern === i.value.trim())));
      warnings.forEach((w) => {
        const line = el("div");
        line.appendChild(el("code", null, w.pattern));
        line.appendChild(document.createTextNode(" " + w.text));
        warning.appendChild(line);
      });
      if (openOverlay) openOverlay.reposition();
    });
    function addRow(value) {
      const row = el("div", "approve-row");
      const inp = document.createElement("input");
      inp.type = "text";
      inp.className = "approve-row-input";
      inp.value = value || "";
      inp.spellcheck = false;
      const del = el("button", "approve-row-del", "✕");
      del.title = "Remove";
      del.addEventListener("click", () => { row.remove(); check(); if (openOverlay) openOverlay.reposition(); });
      inp.addEventListener("input", checkSoon);
      row.appendChild(inp);
      row.appendChild(del);
      rows.appendChild(row);
      return inp;
    }
    list.forEach(addRow);
    pop.appendChild(rows);

    const addBtn = el("button", "approve-add", "+ Add pattern");
    addBtn.addEventListener("click", () => { addRow("").focus(); if (openOverlay) openOverlay.reposition(); });
    pop.appendChild(addBtn);

    pop.appendChild(warning);
    pop.appendChild(el("div", "approve-pop-hint", "One pattern per row · * = wildcard"));
    const acts = el("div", "approve-pop-actions");
    const cancel = el("button", "btn-reject", "Cancel");
    const save = el("button", "btn-approve", "Add & approve");
    cancel.addEventListener("click", () => closeAllOverlays());
    save.addEventListener("click", () => {
      const patterns = values();
      closeAllOverlays();
      setPermCardState(requestId, "approved");
      post("permission.approveAlways", { requestId: requestId, patterns: patterns });
      state.pendingPermissions.delete(requestId);
      updateSendEnabled();
    });
    acts.appendChild(cancel);
    acts.appendChild(save);
    pop.appendChild(acts);
    openPopover(anchorBtn, pop, { align: "start", side: "top", matchWidthEl: card, hAnchorEl: card });
    check();
    setTimeout(() => { const first = rows.querySelector(".approve-row-input"); if (first) first.focus(); }, 0);
  }

  // status → badge label (single source of truth for live + historic cards)
  function permLabel(status) {
    return status === "approved" ? "✓ Approved"
      : status === "applied" ? "✓ Applied"
      : status === "rejected" ? "✕ Rejected"
      : status === "failed" ? "✗ Failed"
      : status === "expired" ? "Expired" : "";
  }
  // approved/applied render green, rejected/failed render red
  function permStatusClass(status) {
    return status === "approved" || status === "applied" ? "approved"
      : status === "rejected" || status === "failed" ? "rejected"
      : status === "expired" ? "expired" : "";
  }

  // "approved" is the transient executing state (the edit/command was allowed and is now running,
  // before the "applied"/"failed" result). Show a spinner at the far right of the card head during
  // it — like the running tool cards — and drop it once the result arrives.
  function setPermSpinner(card, on) {
    if (!card) return;
    const head = card.querySelector(".perm-head");
    if (!head) return;
    const sp = head.querySelector(".perm-spinner");
    if (on && !sp) head.appendChild(el("span", "spinner perm-spinner"));
    else if (!on && sp) sp.remove();
  }

  function setPermCardState(requestId, status) {
    const card = T.inner.querySelector('.perm-card[data-request-id="' + cssEscape(requestId) + '"]');
    if (!card || card.classList.contains("decided")) return null;
    card.classList.add("decided", status, permStatusClass(status));
    card.classList.remove("expanded"); // collapse the diff + hide the buttons
    const st = card.querySelector(".perm-status");
    if (st) st.textContent = permLabel(status);
    setPermSpinner(card, status === "approved"); // spinner while the approved action executes
    if (status === "approved" && state.verbosity === "detailed" && !card.querySelector(".diff, .plan-body, .perm-editreview"))
      card.classList.add("expanded"); // show the output as it comes, like a tool card in this density
    if (status === "rejected") card.classList.add("rejected-by-user"); // the CLI's error result for it is no output
    return card;
  }

  function decidePermission(requestId, behavior, reason) {
    setPermCardState(requestId, behavior === "allow" ? "approved" : "rejected");
    if (behavior === "allow") {
      post("permission.decision", { requestId, behavior: "allow" });
    } else {
      post("permission.decision", { requestId, behavior: "deny", reason: reason || "" });
    }
    state.pendingPermissions.delete(requestId);
    updateSendEnabled();
  }

  // host→web permission.result: an approved edit finished executing (applied / failed)
  function applyPermissionResult(m) {
    const card = T.inner.querySelector('.perm-card[data-request-id="' + cssEscape(m.requestId) + '"]');
    if (!card) return;
    card.classList.remove("approved", "applied", "rejected", "failed");
    card.classList.add("decided", m.status, permStatusClass(m.status));
    const st = card.querySelector(".perm-status");
    const stopped = m.status === "failed" && !!card.dataset.stopRequested; // by the card's stop button
    if (st) st.textContent = stopped ? "Stopped" : permLabel(m.status);
    card.classList.toggle("tool-stopped", stopped);
    setPermSpinner(card, false); // execution finished → drop the spinner
  }

  // host→web mode.update: the permission/plan mode changed host-side (e.g. approving an
  // ExitPlanMode plan exits plan mode → acceptEdits). Refresh the selector label only —
  // no transcript manipulation (unlike session.init).
  function applyModeUpdate(m) {
    if (m.permissionMode) state.permissionMode = m.permissionMode;
    state.planMode = !!m.planMode;
    // Sub-toggles ride along when the host re-pushes the popover state after a settings change
    // (absent on the plan-approval update, which only flips the mode) — so the popover can never
    // show a toggle the host is not actually running with.
    if (m.autoAcceptCommands !== undefined) state.autoAcceptCommands = !!m.autoAcceptCommands;
    if (m.reviewEditsInEditor !== undefined) state.reviewEditsInEditor = !!m.reviewEditsInEditor;
    if (m.reviewEditsAtTurnEnd !== undefined) state.reviewEditsAtTurnEnd = !!m.reviewEditsAtTurnEnd;
    updateModelModeLabel();
  }

  function expirePermissionCard(requestId) {
    setPermCardState(requestId, "expired");  // permission card (no-op if not one)
    expireQuestionCard(requestId);           // question card (no-op if not one)
    state.pendingPermissions.delete(requestId);
    updateSendEnabled();
  }

  // host→web permission.finalize: the host decided an edit-review card (in the editor or via
  // Reject-all) — stamp the card decided + free the composer, exactly like decidePermission does
  // for a chat decision. A later permission.result then upgrades approved → applied/failed.
  function finalizePermissionCard(requestId, status) {
    setPermCardState(requestId, status || "approved");
    state.pendingPermissions.delete(requestId);
    updateSendEnabled();
  }

  // Mark an open question card as expired (host abandoned/timed it out): collapse it and make it
  // read-only by reusing the "answered" styling, but with an "Expired" summary and no answer sent.
  function expireQuestionCard(requestId) {
    const card = T.inner.querySelector('.q-card[data-request-id="' + cssEscape(requestId) + '"]');
    if (card) closeUnansweredQuestion(card, "expired", "Expired — no answer");
  }
  function closeUnansweredQuestion(card, stateClass, summaryText) {
    if (card.classList.contains("answered")) return;
    card.classList.add("answered", stateClass); // answered → collapses + disables the options/input
    card.classList.remove("expanded");
    card.querySelectorAll("textarea").forEach((t) => { t.disabled = true; });
    card.querySelector(".q-title").textContent = "Claude asked";
    card.querySelector(".q-summary").textContent = summaryText;
    const acts = card.querySelector(".q-actions");
    if (acts) acts.remove();
  }

  const QUESTION_CANCELLED = "Cancelled — no answer";
  // ✕ on an open question: no answer goes out and the turn ends (the host stops it like the stop button does), so the
  // user can write what they want instead. A queued prompt stays in the input, as after Stop.
  function cancelQuestion(card, requestId) {
    if (card.classList.contains("answered")) return;
    closeUnansweredQuestion(card, "cancelled", QUESTION_CANCELLED);
    state.pendingPermissions.delete(requestId);
    T.stopRequested = true;
    post("question.cancel", { requestId });
    updateSendEnabled();
    input.focus();
  }

  // -------------------------------------------------------------------------
  // AskUserQuestion — interactive question card (routed via the permission hook).
  // The chosen option(s)/free text go back as question.answer; the host returns
  // them to the CLI as the tool result. Same card is reused read-only for history.
  // -------------------------------------------------------------------------
  // Selection state of one option button — class drives the styling, aria-pressed keeps screen
  // readers in sync (the buttons are toggles, not links).
  function setOptionSelected(btn, on) {
    btn.classList.toggle("sel", !!on);
    btn.setAttribute("aria-pressed", on ? "true" : "false");
  }

  function buildQuestionCard(requestId, questions, prefilled, cancelled) {
    const answered = !!prefilled;
    const card = el("div", "q-card");
    card.dataset.requestId = requestId;
    if (answered) card.classList.add("answered");
    if (cancelled) card.classList.add("cancelled");

    // collapsible header (like permission cards): chevron + title + answer summary
    const head = el("div", "q-head");
    head.appendChild(el("span", "q-chevron", "▸"));
    head.appendChild(el("span", "q-title", answered ? "Claude asked" : "Claude is asking"));
    const summaryEl = el("span", "q-summary");
    if (answered) summaryEl.textContent = cancelled ? QUESTION_CANCELLED : summarizeQuestionAnswers(prefilled);
    head.appendChild(summaryEl);
    if (!answered) {
      const cancelBtn = el("button", "notice-close q-cancel"); // hidden by CSS once the card is settled
      cancelBtn.type = "button";
      cancelBtn.title = "Cancel the question and stop the turn";
      cancelBtn.setAttribute("aria-label", cancelBtn.title);
      cancelBtn.innerHTML = noticeClose.innerHTML; // the ✕ icon of the banners
      cancelBtn.addEventListener("click", (e) => { e.stopPropagation(); cancelQuestion(card, requestId); });
      head.appendChild(cancelBtn);
    }
    head.addEventListener("click", () => {
      if (!card.classList.contains("answered")) return;
      card.classList.toggle("expanded");
      // The body was display:none while collapsed, so any auto-grown textarea measured 0 and is still
      // one row high. Re-measure now that it has a layout, or a multi-line answer shows up clipped.
      if (card.classList.contains("expanded")) states.forEach((s) => s.grow && s.grow());
    });
    card.appendChild(head);

    const body = el("div", "q-body"); // collapses once answered
    card.appendChild(body);

    const states = []; // { q, selected:Set, customGetter }
    // Several questions are paged (one at a time, tab strip + ‹ n/m ›) instead of stacked, so a
    // 3-4 question card doesn't take over the whole chat. A single question renders as before.
    const paged = questions.length > 1;
    const blocks = [];
    const tabs = [];
    let page = 0;
    let counterEl = null, prevBtn = null, nextBtn = null, actionBtn = null;
    questions.forEach((q, qi) => {
      const ans = prefilled && prefilled[qi];
      const preSel = new Set((ans && ans.selected) || []);
      const preCustom = (ans && ans.custom) || "";

      const block = el("div", "q-block");
      if (q.header) block.appendChild(el("span", "q-header", q.header));
      block.appendChild(el("div", "q-question", q.question || ""));
      const multi = !!q.multiSelect;
      if (!answered)
        block.appendChild(el("div", "q-hint", multi
          ? "Select one or more · click a selected option to remove it"
          : "Select one · click it again to deselect"));

      const st = { q: q, selected: new Set(preSel), customEl: null };
      const optsEl = el("div", "q-options");
      (q.options || []).forEach((o) => {
        const label = o && o.label != null ? String(o.label) : String(o);
        const btn = el("button", "q-option");
        btn.appendChild(el("span", "q-option-label", label));
        if (o && o.description) btn.appendChild(el("span", "q-option-desc", o.description));
        setOptionSelected(btn, st.selected.has(label));
        if (!answered) btn.addEventListener("click", () => {
          const wasSel = st.selected.has(label);
          if (multi) {
            if (wasSel) st.selected.delete(label); else st.selected.add(label);
            setOptionSelected(btn, !wasSel);
          } else {
            // Single-select is a RADIO THAT CAN BE CLEARED: clicking the selected option deselects it
            // instead of being a no-op, so a free-text-only answer stays reachable after a stray click
            // (previously the only way out was picking a different option — you could never get back to
            // "no option, just my own text").
            st.selected.clear();
            optsEl.querySelectorAll(".q-option").forEach((e) => setOptionSelected(e, false));
            if (!wasSel) { st.selected.add(label); setOptionSelected(btn, true); }
            // NO auto-submit (and no auto-advance to the next page) here. A single-question, single-select card used to answer the moment an
            // option was clicked, which stole the chance to still type something into the "Other…" field
            // (the guard only checked whether text was ALREADY there). Answering is always an explicit
            // Submit click (or Enter in the free-text field).
          }
          refreshTabs();
        });
        optsEl.appendChild(btn);
      });
      block.appendChild(optsEl);

      // free-text "Other" (the TUI option) — a custom answer alongside the buttons. A TEXTAREA, not a
      // single-line input: these answers are sometimes several lines long. Key handling mirrors the
      // composer exactly (`!e.shiftKey`, app.js "input" keydown): **Enter submits, Shift+Enter inserts a
      // newline** — one convention for both multi-line inputs in the UI. Not checking ctrlKey means
      // Ctrl+Enter keeps submitting too. Starts one row high and grows with its content (CSS caps it).
      const other = document.createElement("textarea");
      other.className = "q-other-input";
      other.rows = 1;
      other.placeholder = "Other… (type a custom answer)";
      other.value = preCustom;
      const growOther = () => {
        other.style.height = "auto";
        other.style.height = other.scrollHeight + "px";
      };
      st.grow = growOther; // so re-expanding a collapsed answered card can re-measure (see head click)
      if (answered) other.disabled = true;
      else {
        other.addEventListener("input", () => { growOther(); refreshTabs(); });
        other.addEventListener("keydown", (e) => {
          if (e.key !== "Enter" || e.shiftKey) return;
          e.preventDefault();
          // paged: Enter moves on to the next question; only the last one submits
          if (paged && qi < questions.length - 1) {
            showPage(qi + 1);
            if (states[qi + 1] && states[qi + 1].customEl) states[qi + 1].customEl.focus();
          } else {
            submit();
          }
        });
      }
      st.customEl = other;
      block.appendChild(other);
      if (!answered)
        block.appendChild(el("div", "q-hint q-other-hint",
          (paged && qi < questions.length - 1 ? "Enter for the next question" : "Enter to submit")
            + " · Shift+Enter for a new line"));
      // Size to the prefilled (history) or empty content once it is in the DOM — scrollHeight needs layout.
      requestAnimationFrame(growOther);

      states.push(st);
      blocks.push(block);
      body.appendChild(block);
    });

    if (paged) {
      // tab per question (its header, ✓ once it has an answer) + ‹ n / m › — above the blocks
      const pager = el("div", "q-pager");
      const tabsEl = el("div", "q-tabs");
      questions.forEach((q, qi) => {
        const tab = el("button", "q-tab", q.header || "Question " + (qi + 1));
        tab.type = "button";
        tab.title = q.question || "";
        tab.addEventListener("click", (e) => { e.stopPropagation(); showPage(qi); });
        tabs.push(tab);
        tabsEl.appendChild(tab);
      });
      pager.appendChild(tabsEl);
      const nav = el("div", "q-nav");
      prevBtn = el("button", "q-nav-btn", "‹");
      prevBtn.type = "button";
      prevBtn.title = "Previous question";
      prevBtn.addEventListener("click", (e) => { e.stopPropagation(); showPage(page - 1); });
      counterEl = el("span", "q-counter");
      nextBtn = el("button", "q-nav-btn", "›");
      nextBtn.type = "button";
      nextBtn.title = "Next question";
      nextBtn.addEventListener("click", (e) => { e.stopPropagation(); showPage(page + 1); });
      nav.appendChild(prevBtn);
      nav.appendChild(counterEl);
      nav.appendChild(nextBtn);
      pager.appendChild(nav);
      body.insertBefore(pager, body.firstChild);
    }

    let warnEl = null;
    if (!answered) {
      const actions = el("div", "q-actions");
      warnEl = el("span", "q-warn", "");
      actions.appendChild(warnEl);
      // paged: "Next" until the last question, then "Submit" (the tabs still allow jumping ahead)
      actionBtn = el("button", "btn-approve", "Submit");
      actionBtn.addEventListener("click", () => {
        if (paged && page < questions.length - 1) showPage(page + 1);
        else submit();
      });
      actions.appendChild(actionBtn);
      body.appendChild(actions);
    }
    refreshTabs();
    showPage(0);

    function showPage(i) {
      if (!paged) return;
      page = Math.max(0, Math.min(blocks.length - 1, i));
      blocks.forEach((b, j) => { b.hidden = j !== page; });
      tabs.forEach((t, j) => t.classList.toggle("active", j === page));
      counterEl.textContent = (page + 1) + " / " + blocks.length;
      prevBtn.disabled = page === 0;
      nextBtn.disabled = page === blocks.length - 1;
      if (actionBtn) actionBtn.textContent = page < blocks.length - 1 ? "Next" : "Submit";
      // a block that was hidden measured its textarea at 0 — size it now that it is visible
      if (states[page] && states[page].grow) requestAnimationFrame(states[page].grow);
    }

    function refreshTabs() {
      tabs.forEach((t, j) => {
        const s = states[j];
        t.classList.toggle("done", !!s && (s.selected.size > 0 || !!(s.customEl && s.customEl.value.trim())));
      });
    }

    function submit() {
      if (card.classList.contains("answered")) return;
      // Nothing picked anywhere and no text: the model would get "(no selection)" and have to ask
      // again. Since a single-select option can now be deselected, an empty card is easy to reach
      // (and Enter in the empty textarea would send it), so say so instead of burning a turn.
      const isEmpty = states.every((s) =>
        s.selected.size === 0 && !((s.customEl && s.customEl.value || "").trim()));
      if (isEmpty) {
        if (warnEl) warnEl.textContent = "Pick an option or type an answer.";
        showPage(0);
        if (states[0] && states[0].customEl) states[0].customEl.focus();
        return;
      }
      if (warnEl) warnEl.textContent = "";
      // Freeze the inputs: this card was built interactive, so unlike a card restored from history
      // its textareas are still enabled and could be typed into after the answer went out.
      states.forEach((s) => { if (s.customEl) s.customEl.disabled = true; });
      const answers = states.map((s) => {
        const custom = (s.customEl && s.customEl.value || "").trim();
        return {
          header: s.q.header || null,
          question: s.q.question || null,
          selected: Array.from(s.selected),
          custom: custom || undefined,
        };
      });
      post("question.answer", { requestId: requestId, answers: answers });
      // collapse like a decided permission card: title→"Claude asked", summary fills, body hides
      card.classList.add("answered");
      card.classList.remove("expanded");
      head.querySelector(".q-title").textContent = "Claude asked";
      summaryEl.textContent = summarizeQuestionAnswers(answers);
      const acts = card.querySelector(".q-actions");
      if (acts) acts.remove();
      state.pendingPermissions.delete(requestId);
      updateSendEnabled();
    }

    return card;
  }

  // compact one-line summary of answers for the collapsed question card
  function summarizeQuestionAnswers(answers) {
    return (answers || []).map((a) => {
      const parts = (a.selected || []).slice();
      if (a.custom) parts.push(a.custom);
      const val = parts.join(", ") || "—";
      return answers.length > 1 && a.header ? a.header + ": " + val : val;
    }).join(" · ");
  }

  function questionRequest(m) {
    // CLI emits the tool_use before the prompt — the question card represents it
    const existingTool = T.inner.querySelector('.tool-card[data-tool-id="' + cssEscape(m.requestId) + '"]');
    if (existingTool) existingTool.remove();
    const card = buildQuestionCard(m.requestId, m.questions || [], null);
    state.pendingPermissions.add(m.requestId);
    applyStatus("waiting-permission");
    updateSendEnabled();
    appendNode(card);
  }

  // Line-based diff via prefix/suffix trim + middle replacement.
  // startLine = 1-based file line where this snippet begins (Edit) so the gutter shows
  // real file line numbers, not snippet-relative ones.
  // opts.noLno: omit the line-number gutters (used for tool-card diffs built from tool input alone,
  // where the file position isn't known — showing "1,2,3…" there would be misleading).
  function buildDiff(oldText, newText, startLine, opts) {
    const noLno = !!(opts && opts.noLno);
    const base = startLine && startLine > 0 ? startLine : 1;
    const wrap = el("div", "diff");
    // line endings don't count: Claude writes "\n", so a Windows file used to show up as changed from top to bottom
    const lines = (t) => (String(t) === "" ? [] : String(t).replace(/\r\n/g, "\n").split("\n"));
    const oldLines = lines(oldText), newLines = lines(newText);
    let start = 0;
    while (start < oldLines.length && start < newLines.length && oldLines[start] === newLines[start]) start++;
    let endO = oldLines.length, endN = newLines.length;
    while (endO > start && endN > start && oldLines[endO - 1] === newLines[endN - 1]) { endO--; endN--; }

    // size the line-number gutters to the largest number so columns line up
    const maxNo = base + Math.max(oldLines.length, newLines.length) - 1;
    wrap.style.setProperty("--lno-ch", (String(maxNo).length + 0.5) + "ch");

    const addLine = (oldNo, newNo, sign, cls, txt) => {
      const line = el("div", "diff-line " + cls);
      if (!noLno) {
        line.appendChild(el("span", "diff-lno", oldNo == null ? "" : String(oldNo)));
        line.appendChild(el("span", "diff-lno", newNo == null ? "" : String(newNo)));
      }
      line.appendChild(el("span", "diff-sign", sign));
      line.appendChild(el("span", "diff-text", txt));
      wrap.appendChild(line);
    };
    // long unchanged stretches are folded: a Write shows the whole file, however small the change is
    const addContext = (from, to, shift, keepHead, keepTail) => {
      const add = (a, b) => { for (let i = a; i < b; i++) addLine(base + i, base + i + shift, " ", "", oldLines[i]); };
      const hidden = to - from - keepHead - keepTail;
      if (hidden < 8) { add(from, to); return; }
      add(from, from + keepHead);
      const fold = el("button", "diff-fold", "⋯ " + hidden + " unchanged lines");
      fold.type = "button";
      fold.addEventListener("click", (e) => {
        e.stopPropagation();
        const end = wrap.lastChild;
        add(from + keepHead, to - keepTail);
        while (end.nextSibling) wrap.insertBefore(end.nextSibling, fold);
        fold.remove();
      });
      wrap.appendChild(fold);
      add(to - keepTail, to);
    };
    if (start === oldLines.length && start === newLines.length && String(oldText) !== String(newText)) {
      wrap.appendChild(el("div", "diff-note", "Only the line endings change."));
      return wrap;
    }
    addContext(0, start, 0, 0, 3);
    for (let i = start; i < endO; i++) addLine(base + i, null, "-", "diff-del", oldLines[i]);
    for (let i = start; i < endN; i++) addLine(null, base + i, "+", "diff-add", newLines[i]);
    addContext(endO, oldLines.length, endN - endO, 3, 0);
    return wrap;
  }

  // Inline diff for a bare tool-use card, built from the tool INPUT alone (no file access), so an
  // Edit/Write/MultiEdit card that didn't go through the approval/diff path still shows red/green
  // instead of raw JSON. Returns null for tools without a diffable input. Line numbers are omitted
  // (the input carries no file position).
  function toolDiffBody(name, input) {
    if (!input) return null;
    if (name === "Edit") {
      if (input.old_string == null && input.new_string == null) return null;
      return buildDiff(input.old_string || "", input.new_string || "", 0, { noLno: true });
    }
    if (name === "Write") {
      if (input.content == null) return null;
      return buildDiff("", input.content || "", 0, { noLno: true }); // whole content as additions
    }
    if (name === "MultiEdit" && Array.isArray(input.edits) && input.edits.length) {
      const wrap = el("div", "tool-multidiff");
      input.edits.forEach((e) => {
        if (!e) return;
        wrap.appendChild(buildDiff(e.old_string || "", e.new_string || "", 0, { noLno: true }));
      });
      return wrap;
    }
    return null;
  }

  // Fills a .tool-body with the inline diff when the tool has a diffable input, else the raw JSON.
  function fillToolBody(bodyWrap, name, input) {
    const diff = toolDiffBody(name, input);
    if (diff) {
      bodyWrap.classList.add("has-diff"); // drop the body padding so the diff spans full width
      bodyWrap.appendChild(diff);
      return;
    }
    // Bash/PowerShell: the whole command as code (the head shows the description, the badges the timeout)
    if (isShellTool(name) && input && input.command) {
      const pre = el("pre", "tool-cmd");
      pre.appendChild(el("span", "tool-cmd-prompt", name === "PowerShell" ? "PS> " : "$ "));
      pre.appendChild(document.createTextNode(String(input.command)));
      bodyWrap.appendChild(pre);
      return;
    }
    // flat inputs (Grep, Glob, Read, WebFetch, Agent, most MCP tools …) as a readable list instead of JSON
    const params = toolParamList(input);
    if (params) {
      bodyWrap.appendChild(params);
      return;
    }
    const pre = el("pre");
    pre.textContent = prettyJson(input);
    bodyWrap.appendChild(pre);
  }

  /** Body of a permission card without a diff: for a command what it is for, the full command and its
      timeout — the decision needs exactly that; other flat inputs as rows; JSON as the last resort. */
  function permInputBody(toolName, input) {
    const j = el("div", "perm-json");
    if (isShellTool(toolName) && input && input.command) {
      if (input.description) j.appendChild(el("div", "perm-cmd-desc", String(input.description)));
      const pre = el("pre", "tool-cmd");
      pre.appendChild(el("span", "tool-cmd-prompt", toolName === "PowerShell" ? "PS> " : "$ "));
      pre.appendChild(document.createTextNode(String(input.command)));
      j.appendChild(pre);
      const meta = toolHeadMeta(toolName, input).map((b) => b.title).join(" · ");
      if (meta) j.appendChild(el("div", "perm-cmd-meta", meta));
      return j;
    }
    const params = toolParamList(input);
    if (params) { j.appendChild(params); return j; }
    const pre = el("pre");
    pre.textContent = prettyJson(input);
    j.appendChild(pre);
    return j;
  }

  // Friendlier names for the terse tool parameters (Grep's ripgrep flags above all).
  const PARAM_LABELS = {
    "-i": "ignore case", "-n": "line numbers", "-A": "lines after", "-B": "lines before", "-C": "context lines",
    output_mode: "output", head_limit: "max results", file_path: "file", notebook_path: "notebook",
    run_in_background: "background", subagent_type: "agent type",
  };

  /** Key/value rows for an input whose values are all plain (string/number/bool) — null otherwise, so
      nested inputs keep the JSON view. Multi-line values (an Agent prompt) wrap as they are. */
  function toolParamList(input) {
    if (!input || typeof input !== "object" || Array.isArray(input)) return null;
    const keys = Object.keys(input).filter((k) => input[k] != null && input[k] !== "");
    if (!keys.length || keys.length > 14) return null;
    if (keys.some((k) => typeof input[k] === "object")) return null;
    const list = el("div", "tool-params");
    keys.forEach((k) => {
      const v = input[k];
      const row = el("div", "tool-param");
      const key = el("span", "tool-param-key", PARAM_LABELS[k] || k);
      if (PARAM_LABELS[k]) key.title = k;
      row.appendChild(key);
      row.appendChild(el("span", "tool-param-val", typeof v === "boolean" ? (v ? "yes" : "no") : String(v)));
      list.appendChild(row);
    });
    return list;
  }

  // -------------------------------------------------------------------------
  // Turn result / usage / error
  // -------------------------------------------------------------------------
  function turnResult(m) {
    if (m.contextTokens != null) state.contextTokens = m.contextTokens; // /compact note + Context meter
    if (m.contextWindow) state.contextWindow = m.contextWindow;
    if (m.limits) state.limits = m.limits;
    T.taskBatchClosed = true; // next turn's first TaskCreate starts a fresh task list
    retryMissingFileRefs(); // files Claude named before creating them exist now
    clearRunningAgents();   // turn ended → no agents can still be running
    updateStatusbar();
    // Turns the CLI starts by itself while background tasks run (followUp: each reported task event gets
    // a short reaction) don't get a footer each: theirs folds into the footer of the turn before, which
    // moves below the newest message and sums duration, tokens and cost. A prompt you send starts a new sum.
    const cur = { d: m.durationMs || 0, t: m.turnOutputTokens || 0, c: m.costUsd || 0, n: 1 };
    let base = { d: 0, t: 0, c: 0, n: 0 };
    if (m.followUp && T.footerChain) {
      if (T.curTurnFooter) {
        base = T.footerChain.base;            // another result of the same follow-up turn → replace, don't add
      } else {
        base = T.footerChain.total;           // first result of this follow-up → the chain so far is the base
        if (T.footerChain.divider) T.footerChain.divider.remove();
        if (T.footerChain.footer) T.footerChain.footer.remove();
      }
    }
    // Collapse multiple result events in one turn (subagent results + the main total) to a single
    // footer: drop the previous one from THIS turn, then render the latest (see T.curTurnFooter note).
    if (T.curTurnDivider) { T.curTurnDivider.remove(); T.curTurnDivider = null; }
    if (T.curTurnFooter) { T.curTurnFooter.remove(); T.curTurnFooter = null; }
    const total = { d: base.d + cur.d, t: base.t + cur.t, c: base.c + cur.c, n: base.n + cur.n };
    // turn separator + footer: elapsed time · tokens generated this turn · cost
    T.curTurnDivider = el("hr", "turn-divider");
    appendNode(T.curTurnDivider);
    const parts = [];
    if (m.durationMs != null || total.d) parts.push(formatDuration(total.d));
    if (total.t) parts.push(formatNum(total.t) + " tok");
    // costUsd = this turn's share (host: session total minus the previous total; null when unknown)
    if (total.c) parts.push(formatCost(total.c));
    if (parts.length) {
      T.curTurnFooter = el("div", "sys-note turn-footer", parts.join(" · "));
      const tip = [total.n > 1
        ? "Duration · tokens generated · cost of this turn and the " + (total.n - 1)
          + " follow-up turn" + (total.n > 2 ? "s" : "") + " background tasks triggered"
        : "Duration · tokens generated in this turn · its cost"];
      if (m.sessionCostUsd) tip.push("Session total so far: " + formatCost(m.sessionCostUsd));
      tip.push("Cost at API list prices — with a Claude subscription this is not billed.");
      T.curTurnFooter.title = tip.join("\n");
      appendNode(T.curTurnFooter);
    }
    T.footerChain = { base, total, divider: T.curTurnDivider, footer: T.curTurnFooter };
  }

  // -------------------------------------------------------------------------
  // Running Task subagents — a live list with a spinner per agent, pinned at the
  // bottom of the chat (above the composer) while they run.
  // -------------------------------------------------------------------------
  function agentStart(id, label) {
    if (!id || state.runningAgents.some((a) => a.id === id)) return;
    state.runningAgents.push({ id, label: label || "Agent" });
    renderRunningAgents();
  }
  function agentEnd(id) {
    if (!id) return;
    const before = state.runningAgents.length;
    state.runningAgents = state.runningAgents.filter((a) => a.id !== id);
    if (state.runningAgents.length !== before) renderRunningAgents();
  }
  function clearRunningAgents() {
    if (!state.runningAgents.length) return;
    state.runningAgents = [];
    renderRunningAgents();
  }
  /** The subagents the turn waits for, then those in the background (from background.tasks — they outlive the turn). */
  function renderRunningAgents() {
    if (!isActiveTab()) return;
    const background = T.backgroundTasks.filter(isBackgroundAgent);
    const rows = state.runningAgents.map((a) => runningRow(a.label))
      .concat(background.map((t) => runningRow(t.description || "Agent", t.id, "agent")));
    renderRunningList(agentsRunningEl, rows, rows.length === 1 ? "Agent running" : rows.length + " agents running");
  }
  function renderRunningList(host, rows, title) {
    host.innerHTML = "";
    host.hidden = !rows.length;
    if (!rows.length) return;
    host.appendChild(el("div", "agents-running-head", title));
    rows.forEach((r) => host.appendChild(r));
  }
  /** `stopId`: it runs in the background and can be stopped on its own. */
  function runningRow(text, stopId, kind) {
    const row = el("div", "agent-run-row");
    row.appendChild(el("span", "spinner"));
    const label = el("span", "agent-run-label", text);
    label.title = text;
    row.appendChild(label);
    if (!stopId) return row;
    if (kind === "agent") {
      const where = el("span", "agent-run-where", "in background");
      where.title = "Claude does not wait for this agent — you can go on chatting. It reports back when it is done.";
      row.appendChild(where);
    }
    const stop = el("button", "tool-stop-btn");
    stop.type = "button";
    stop.title = kind === "agent" ? "Stop this agent" : "Stop this background task";
    stop.setAttribute("aria-label", stop.title);
    stop.appendChild(iconStop());
    stop.addEventListener("click", () => {
      stop.disabled = true;
      stop.title = "Stopping…";
      post("background.stop", { id: stopId });
    });
    row.appendChild(stop);
    return row;
  }

  // -------------------------------------------------------------------------
  // What runs in the background (host→web background.tasks): commands started with run_in_background, monitors
  // (kind "task", this bar) and background agents (kind "agent", shown with the other agents). They outlive the turn: the turn
  // is handed back (you can answer right away, the message goes into the same CLI process) while the lists show what
  // still runs, each with a stop button (web→host background.stop). Host-driven: replaced on every message.
  // -------------------------------------------------------------------------
  const isBackgroundAgent = (t) => t.kind === "agent";
  function renderBackgroundTasks(tasks) {
    T.backgroundTasks = Array.isArray(tasks) ? tasks.slice() : [];
    renderBackgroundTasksChrome();
    renderRunningAgents();
  }
  function renderBackgroundTasksChrome() {
    if (!isActiveTab()) return;
    const rows = T.backgroundTasks.filter((t) => !isBackgroundAgent(t)).map((t) => runningRow(t.description || "Background task", t.id, "task"));
    renderRunningList(bgTasksEl, rows, rows.length === 1 ? "Background task running" : rows.length + " background tasks running");
  }

  // A subagent (Task tool) finished: its own time · tokens · cost, shown as a subordinate
  // "Agent" footer (accent rail, no turn divider) so it reads as work nested inside the turn
  // rather than a second turn end. The turn's own footer (turnResult) still marks the real end,
  // and its totals include this subagent's usage.
  // Two sources: current CLIs (2.1.287) report a subagent only through its hand-back — duration, tool
  // uses, totalTokens (everything it processed, context included), model; no cost. Older CLIs sent a
  // result event of their own (turnOutputTokens/costUsd).
  function agentResult(m) {
    agentEnd(m.parentToolUseId); // the subagent that produced this result is done
    const parts = [];
    if (m.durationMs != null) parts.push(formatDuration(m.durationMs));
    if (m.toolUses != null) parts.push(m.toolUses + (m.toolUses === 1 ? " tool use" : " tool uses"));
    if (m.totalTokens) parts.push(formatNum(m.totalTokens) + " tok");
    if (m.turnOutputTokens) parts.push(formatNum(m.turnOutputTokens) + " tok");
    if (m.costUsd) parts.push(formatCost(m.costUsd));
    if (!parts.length) return;
    const row = el("div", "sys-note agent-footer");
    row.appendChild(el("span", "agent-footer-label", m.isError ? "Agent failed" : "Agent finished"));
    row.appendChild(el("span", "agent-footer-meta", parts.join(" · ")));
    if (m.totalTokens) {
      row.title = "Tokens the subagent processed, its own context included"
        + (m.model ? " · " + m.model : "") + "\nIts cost is part of the turn's cost.";
    }
    appendNode(row);
  }

  // USD → compact label: $0.012 (sub-dollar → 3 decimals), $1.23 (≥ $1 → 2), <$0.001 for tiny
  function formatCost(usd) {
    const n = Number(usd) || 0;
    if (n > 0 && n < 0.001) return "<$0.001";
    return "$" + n.toFixed(n < 1 ? 3 : 2);
  }

  // ms → human-readable elapsed, e.g. 9300 → "9s", 130000 → "2m 10s", 3725000 → "1h 2m"
  function formatDuration(ms) {
    const total = Math.max(0, Math.round(Number(ms) / 1000));
    const h = Math.floor(total / 3600);
    const mnt = Math.floor((total % 3600) / 60);
    const s = total % 60;
    if (h > 0) return h + "h " + mnt + "m";
    if (mnt > 0) return mnt + "m " + s + "s";
    return s + "s";
  }
  function usageUpdate(m) {
    if (m.tokens != null) state.tokens = m.tokens;
    if (m.contextTokens != null) state.contextTokens = m.contextTokens;
    if (m.contextWindow) state.contextWindow = m.contextWindow;
    if (m.sessionPct != null) state.limits.sessionPct = m.sessionPct;
    if (m.weeklyPct != null) state.limits.weeklyPct = m.weeklyPct;
    if (m.sessionResetsAt !== undefined) state.limits.sessionResetsAt = m.sessionResetsAt;
    if (m.weeklyResetsAt !== undefined) state.limits.weeklyResetsAt = m.weeklyResetsAt;
    if (m.sessionFetchedAt !== undefined) state.limits.sessionFetchedAt = m.sessionFetchedAt;
    if (m.weeklyFetchedAt !== undefined) state.limits.weeklyFetchedAt = m.weeklyFetchedAt;
    if (m.plan) state.plan = m.plan;
    updateStatusbar();
  }
  function errorMessage(message) {
    const block = el("div", "error-block", message || "An error occurred.");
    appendNode(block);
    applyStatus("error", "Error");
    updateSendEnabled();
  }

  // -------------------------------------------------------------------------
  // Notification stack — transient, dismissible banners at the top of the chat for incidental
  // action failures (e.g. "couldn't open this file") and other host notices. Distinct from the
  // transcript error block: these are NOT part of the conversation and never touch the turn status.
  // Several can show at once; each is individually closable, and `autoClose` (ms) removes it on a
  // timer. Identical messages are de-duplicated (the existing banner's auto-close timer is reset)
  // so repeatedly clicking a broken open button doesn't stack copies.
  // -------------------------------------------------------------------------
  const NOTIFY_ICONS = {
    error: '<circle cx="12" cy="12" r="9"/><path d="M12 8v5M12 16h.01"/>',
    warning: '<path d="M10.3 3.7 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.7a2 2 0 0 0-3.4 0z"/><path d="M12 9v4M12 17h.01"/>',
    info: '<circle cx="12" cy="12" r="9"/><path d="M12 8h.01M11 12h1v4h1"/>',
  };
  function showNotify(m) {
    if (!notifyStackEl) return;
    const level = NOTIFY_ICONS[m.level] ? m.level : "error";
    const message = m.message || "Something went wrong.";
    // De-dupe: if the same message is already showing, just restart its auto-close timer.
    const existing = Array.prototype.find.call(
      notifyStackEl.children, (n) => n.dataset.msg === message && n.dataset.level === level);
    if (existing) { armNotifyAutoClose(existing, m.autoClose); return; }

    const item = el("div", "notify-item notify-" + level);
    item.setAttribute("role", level === "error" ? "alert" : "status");
    item.dataset.msg = message;
    item.dataset.level = level;
    item.appendChild(svg(NOTIFY_ICONS[level], { width: 15, height: 15, class: "notify-icon" }));
    item.appendChild(el("div", "notify-text", message));
    const close = el("button", "notify-close");
    close.type = "button";
    close.title = "Dismiss";
    close.setAttribute("aria-label", "Dismiss");
    close.appendChild(svg('<path d="M6 6l12 12M18 6L6 18"/>', { width: 14, height: 14, "stroke-width": 2 }));
    close.addEventListener("click", () => dismissNotify(item));
    item.appendChild(close);
    notifyStackEl.appendChild(item);
    notifyStackEl.hidden = false;
    armNotifyAutoClose(item, m.autoClose);
  }
  function armNotifyAutoClose(item, autoClose) {
    if (item._notifyTimer) { clearTimeout(item._notifyTimer); item._notifyTimer = null; }
    const ms = Number(autoClose) || 0;
    if (ms > 0) item._notifyTimer = setTimeout(() => dismissNotify(item), ms);
  }
  function dismissNotify(item) {
    if (!item) return;
    if (item._notifyTimer) { clearTimeout(item._notifyTimer); item._notifyTimer = null; }
    item.remove();
    if (notifyStackEl && !notifyStackEl.children.length) notifyStackEl.hidden = true;
  }

  // -------------------------------------------------------------------------
  // Historic messages (transcript.load)
  // -------------------------------------------------------------------------
  function renderHistoricMessage(msg) {
    // Everything this message renders is greyed out when it was rewound past (host sets `rewound`).
    const before = T.inner.lastChild;
    renderHistoricMessageInner(msg);
    if (!msg.rewound) return;
    let node = before ? before.nextSibling : T.inner.firstChild;
    while (node) {
      if (node.classList) {
        node.classList.add("rewound");
        if (msg.rewoundBy) node.dataset.rewoundBy = msg.rewoundBy;
      }
      node = node.nextSibling;
    }
  }

  function renderHistoricMessageInner(msg) {
    switch (msg.role) {
      case "user": {
        const { row, body } = makeMsgRow("user", "›", msg.ts);
        body.classList.add("md");
        body.appendChild(renderMarkdown(msg.text || "", { user: true }));
        appendMsgAttachments(body, msg.attachments);
        row.dataset.prompt = msg.text || "";
        if (msg.id) row.dataset.msgId = msg.id;
        if (msg.rewound) row.classList.add("rewound");
        T.lastUserRow = row;
        if (msg.checkpointSha) attachRewindButton(row, msg.checkpointSha);
        T.inner.appendChild(row);
        break;
      }
      case "assistant": {
        const { row, body } = makeMsgRow("assistant", "✳", msg.ts);
        body.classList.add("md");
        body.appendChild(renderMarkdown(msg.text || ""));
        addCopyMarkdownButton(body, msg.text || "");
        T.inner.appendChild(row);
        break;
      }
      case "question": {
        const card = buildQuestionCard(msg.id, msg.questions || [], msg.answers || [], msg.status === "cancelled");
        T.inner.appendChild(card);
        break;
      }
      case "tool": {
        // NOTE: intentionally NOT calling trackTaskTool here — the tasks banner is a live-turn aid,
        // not part of a reopened (historic) chat. loadTranscript() resets the banner and we leave it
        // empty for history.
        if (isShowTool(msg.toolName)) {
          T.inner.appendChild(showCard(msg.id, msg.toolName, msg.input, msg.status || "running", msg.summary));
          break;
        }
        const card = el("div", "tool-card" + collapsedInit());
        card.dataset.headLabel = "1"; // a historic head never shows the result line → output goes in the body
        const head = el("div", "tool-head");
        head.appendChild(toolIcon(msg.toolName));
        head.appendChild(el("span", "tool-name", msg.toolName || "Tool"));
        const hLabel = toolHeadLabel(msg.toolName, msg.input);
        const hSummary = el("span", "tool-summary",
          hLabel || (isMcpTool(msg.toolName) ? "" : (msg.status === "error" ? "error" : "ok")));
        if (hLabel) hSummary.title = toolHeadTitle(msg.toolName, msg.input, hLabel);
        head.appendChild(hSummary);
        const tOpenBtn = openFileButton(cardFilePath(msg.toolName, msg.input, msg.diff));
        if (tOpenBtn) head.appendChild(tOpenBtn);
        appendToolHeadMeta(head, msg.toolName, msg.input);
        const status = el("span", "tool-status");
        status.appendChild(msg.status === "error" ? iconCross() : iconCheck());
        head.appendChild(status);
        card.classList.add(msg.status === "error" ? "tool-err" : "tool-ok");
        const bodyWrap = el("div", "tool-body");
        fillToolBody(bodyWrap, msg.toolName, msg.input);
        card.appendChild(head); card.appendChild(bodyWrap);
        // the output is recorded since 1.4.5 (capped); older chats have none
        if (msg.summary) appendToolOutput(card, msg.toolName, msg.summary, msg.status === "error");
        head.addEventListener("click", () => card.classList.toggle("collapsed"));
        T.inner.appendChild(card);
        break;
      }
      case "permission": {
        const status = msg.status || "approved";
        const card = el("div", "perm-card decided" + (msg.autoApproved ? " auto-approved" : ""));
        const sc = permStatusClass(status);
        if (sc) card.classList.add(status, sc);
        const head = el("div", "perm-head");
        head.appendChild(toolIcon(msg.toolName)); // same icon set as tool cards (pencil for Edit/Write)
        head.appendChild(el("span", "perm-tool", msg.toolName || "Permission"));
        head.appendChild(el("span", "perm-path", cardHeadDetail(msg)));
        const pOpenBtn = openFileButton(cardFilePath(msg.toolName, msg.input, msg.diff));
        if (pOpenBtn) head.appendChild(pOpenBtn);
        head.appendChild(el("span", "perm-status", permLabel(status)));
        card.appendChild(head);
        const body = el("div", "perm-body");
        if (msg.diff && (msg.diff.oldText != null || msg.diff.newText != null)) {
          body.appendChild(buildDiff(msg.diff.oldText || "", msg.diff.newText || "", msg.diff.startLine || 1));
        } else {
          body.appendChild(permInputBody(msg.toolName, msg.input));
        }
        card.appendChild(body);
        if (msg.id != null) card.dataset.requestId = msg.id; // page reloaded while it runs → its result still lands here
        if (status === "rejected") card.classList.add("rejected-by-user");
        if (msg.summary) appendPermOutput(card, msg.summary, status === "failed");
        head.addEventListener("click", () => card.classList.toggle("expanded"));
        T.inner.appendChild(card);
        break;
      }
      case "error": {
        T.inner.appendChild(el("div", "error-block", msg.text || "Error"));
        break;
      }
      case "system": {
        T.inner.appendChild(el("div", "sys-note", msg.text || ""));
        break;
      }
      case "rewind": {
        T.inner.appendChild(buildRewindNote(msg));
        break;
      }
      default: {
        const { row, body } = makeMsgRow("system", "", msg.ts);
        body.textContent = msg.text || "";
        T.inner.appendChild(row);
      }
    }
  }

  // -------------------------------------------------------------------------
  // Markdown renderer — escapes first, then transforms (no raw innerHTML of model text)
  // -------------------------------------------------------------------------
  function escapeHtml(s) {
    return String(s)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  /**
   * CommonMark/GFM subset: paragraphs, headings, nested lists (with task boxes), quotes, rules, tables, fenced code.
   * opts.user = a prompt: shown as typed, so line breaks stay and "# …" is no heading (pasted shell comments).
   * opts.refs = false = no file links (text that does not come from a chat).
   */
  function renderMarkdown(src, opts) {
    opts = opts || {};
    const frag = document.createDocumentFragment();
    const text = String(src == null ? "" : src).replace(/\r\n?/g, "\n")
      // a fence glued to text ("fix this: ```" / "foo();```") gets its own line
      .replace(/^([^\n`]*[^\n`\s])[ \t]*(```[^\n`]*)$/gm, "$1\n$2");
    renderBlocks(text.split("\n"), frag, opts, 0, false);
    if (opts.refs !== false) queueFileRefs(frag);
    return frag;
  }

  const RE_FENCE = /^\s*(`{3,}|~{3,})([^`]*)$/;
  const RE_HEADING = /^ {0,3}(#{1,6})\s+(\S.*?)(?:\s+#+)?\s*$/;
  const RE_RULE = /^ {0,3}(?:(?:-\s*){3,}|(?:\*\s*){3,}|(?:_\s*){3,})$/;
  const RE_QUOTE = /^ {0,3}> ?/;
  const RE_ITEM = /^\s*([-*+]|\d{1,9}[.)])\s+(\S.*)$/;
  const MD_MAX_DEPTH = 10;

  /** Width of the leading whitespace (a tab reaches to the next multiple of 4). */
  function indentOf(line) {
    let n = 0;
    for (let i = 0; i < line.length; i++) {
      if (line[i] === " ") n++;
      else if (line[i] === "\t") n += 4 - (n % 4);
      else break;
    }
    return n;
  }
  /** Removes up to n columns of leading whitespace. */
  function dedent(line, n) {
    let i = 0, w = 0;
    while (i < line.length && w < n) {
      if (line[i] === " ") w++;
      else if (line[i] === "\t") w += 4 - (w % 4);
      else break;
      i++;
    }
    return " ".repeat(Math.max(0, w - n)) + line.slice(i);
  }
  const closesFence = (line, open) => {
    const m = RE_FENCE.exec(line);
    return !!m && !m[2].trim() && m[1][0] === open[0] && m[1].length >= open.length;
  };

  /** tight = inside a list without blank lines: text goes straight into the item, without paragraph spacing. */
  function renderBlocks(lines, parent, opts, depth, tight) {
    let para = [];
    const flush = () => {
      if (!para.length) return;
      const p = document.createElement(tight ? "span" : "p");
      p.innerHTML = renderInline(para.join("\n"), opts);
      parent.appendChild(p);
      para = [];
    };
    let i = 0;
    while (i < lines.length) {
      const line = lines[i];
      if (!line.trim()) { flush(); i++; continue; }

      const fence = RE_FENCE.exec(line);
      if (fence) {
        flush();
        const indent = indentOf(line), code = [];
        for (i++; i < lines.length && !closesFence(lines[i], fence[1]); i++) code.push(dedent(lines[i], indent));
        i++; // the closing fence (an unclosed one runs to the end: the answer was cut off)
        parent.appendChild(buildCodeBlock(fence[2].trim(), code.join("\n")));
        continue;
      }
      // GFM table: a header row (with a pipe) followed by a delimiter row (---|:--:|…)
      if (line.indexOf("|") >= 0 && i + 1 < lines.length && isTableDelimiter(lines[i + 1])) {
        flush();
        const headers = splitTableRow(line);
        const aligns = splitTableRow(lines[i + 1]).map(cellAlign);
        const rows = [];
        for (i += 2; i < lines.length && lines[i].trim() !== "" && lines[i].indexOf("|") >= 0; i++) rows.push(splitTableRow(lines[i]));
        parent.appendChild(buildTable(headers, aligns, rows, opts));
        continue;
      }
      const heading = opts.user ? null : RE_HEADING.exec(line);
      if (heading) {
        flush();
        const h = document.createElement("h" + heading[1].length);
        h.innerHTML = renderInline(heading[2], opts);
        parent.appendChild(h);
        i++;
        continue;
      }
      if (RE_RULE.test(line)) {
        flush();
        parent.appendChild(document.createElement("hr"));
        i++;
        continue;
      }
      if (depth < MD_MAX_DEPTH && RE_QUOTE.test(line)) {
        flush();
        const inner = [];
        for (; i < lines.length && RE_QUOTE.test(lines[i]); i++) inner.push(lines[i].replace(RE_QUOTE, ""));
        const quote = document.createElement("blockquote");
        renderBlocks(inner, quote, opts, depth + 1, false);
        parent.appendChild(quote);
        continue;
      }
      const item = depth < MD_MAX_DEPTH ? RE_ITEM.exec(line) : null;
      // in the middle of a paragraph only "1." starts a numbered list ("… in\n2024. That …")
      if (item && !(para.length && /\d/.test(item[1]) && parseInt(item[1], 10) !== 1)) {
        flush();
        i = renderList(lines, i, parent, opts, depth);
        continue;
      }
      para.push(line.replace(/^\s+/, ""));
      i++;
    }
    flush();
  }

  /** Renders the list that starts at line i and returns the line after it. */
  function renderList(lines, i, parent, opts, depth) {
    const isOrdered = (m) => /\d/.test(m[1]);
    const first = RE_ITEM.exec(lines[i]);
    const ordered = isOrdered(first), base = indentOf(lines[i]);
    const items = [];
    let loose = false, gap = false;
    while (i < lines.length) {
      const m = RE_ITEM.exec(lines[i]);
      const indent = indentOf(lines[i]);
      if (!m || isOrdered(m) !== ordered || Math.abs(indent - base) > 1 || RE_RULE.test(lines[i])) break;
      if (gap) loose = true;
      const body = [m[2]], content = indent + m[1].length + 1; // the column the item's text starts at
      let open = RE_FENCE.exec(m[2]);
      open = open && open[1];
      // everything indented below the marker belongs to the item — and a code block started there, however it is indented
      for (i++; i < lines.length; i++) {
        const l = lines[i], ind = indentOf(l);
        if (open) {
          body.push(dedent(l, Math.min(ind, content)));
          if (closesFence(l, open)) open = null;
          continue;
        }
        if (!l.trim()) { body.push(""); continue; }
        if (ind < indent + 2) break;
        if (body[body.length - 1] === "") loose = true;
        body.push(dedent(l, Math.min(ind, content)));
        const f = RE_FENCE.exec(l);
        open = f && f[1];
      }
      gap = false;
      while (body.length > 1 && body[body.length - 1] === "") { body.pop(); gap = true; }
      items.push(body);
    }
    const list = document.createElement(ordered ? "ol" : "ul");
    if (ordered && parseInt(first[1], 10) !== 1) list.start = parseInt(first[1], 10);
    items.forEach((body) => {
      const li = document.createElement("li");
      const task = /^\[([ xX])\]\s+/.exec(body[0]);
      if (task) {
        body[0] = body[0].slice(task[0].length);
        li.className = "md-task";
        li.appendChild(el("span", "md-task-box", task[1] === " " ? "☐" : "☑"));
      }
      renderBlocks(body, li, opts, depth + 1, !loose);
      list.appendChild(li);
    });
    parent.appendChild(list);
    return i;
  }

  // GFM table helpers ------------------------------------------------------
  // delimiter row: contains a pipe + only dash/colon/pipe/space cells, e.g. | --- | :-: |
  function isTableDelimiter(line) {
    const t = line.trim();
    if (t.indexOf("|") < 0 || t.indexOf("-") < 0) return false;
    return /^\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?$/.test(t);
  }
  function splitTableRow(line) {
    let s = line.trim();
    if (s.startsWith("|")) s = s.slice(1);
    if (s.endsWith("|")) s = s.slice(0, -1);
    return s.split(/(?<!\\)\|/).map((c) => c.replace(/\\\|/g, "|").trim()); // "\|" is a pipe in the text
  }
  function cellAlign(cell) {
    const c = cell.trim();
    const l = c.startsWith(":"), r = c.endsWith(":");
    return l && r ? "center" : r ? "right" : l ? "left" : "";
  }
  function buildTable(headers, aligns, rows, opts) {
    const wrap = el("div", "md-table-wrap");
    const tbl = document.createElement("table");
    tbl.className = "md-table";
    const thead = document.createElement("thead");
    const htr = document.createElement("tr");
    headers.forEach((h, idx) => {
      const th = document.createElement("th");
      th.innerHTML = renderInline(h, opts);
      if (aligns[idx]) th.style.textAlign = aligns[idx];
      htr.appendChild(th);
    });
    thead.appendChild(htr);
    tbl.appendChild(thead);
    const tbody = document.createElement("tbody");
    rows.forEach((r) => {
      const tr = document.createElement("tr");
      for (let c = 0; c < headers.length; c++) {
        const td = document.createElement("td");
        td.innerHTML = renderInline(r[c] != null ? r[c] : "", opts);
        if (aligns[c]) td.style.textAlign = aligns[c];
        tr.appendChild(td);
      }
      tbody.appendChild(tr);
    });
    tbl.appendChild(tbody);
    wrap.appendChild(tbl);
    return wrap;
  }

  // Emphasis marks count only at word boundaries: my_var_name, a*b*c and 5 * 3 * 2 stay as they are.
  const RE_BOLD = /\*\*(?!\s)([^*]+)(?<!\s)\*\*/g;
  const RE_ITALIC_STAR = /(?<![\p{L}\p{N}_*])\*(?![\s*])([^*\n]+)(?<!\s)\*(?![\p{L}\p{N}_*])/gu;
  const RE_ITALIC_LINE = /(?<![\p{L}\p{N}_])_(?![\s_])([^_\n]+)(?<!\s)_(?![\p{L}\p{N}_])/gu;

  // Something that may be a file in the workspace: Core/Foo.cs, Foo.cs:42, C:\repo\Foo.cs#L12 — applied to escaped text.
  // The host decides whether it exists (queueFileRefs), so this only has to be roughly right.
  const RE_PATH = new RegExp(
    "(?<![\\p{L}\\p{N}_@:/\\\\.\\-%~])"
    + "(?:[A-Za-z]:[\\\\/])?(?:[\\p{L}\\p{N}_.\\-+]+[\\\\/])*[\\p{L}\\p{N}_.\\-+]*\\.[A-Za-z][A-Za-z0-9]{0,9}"
    + "(?::\\d+(?:[-:]\\d+)?|#L\\d+(?:-L?\\d+)?|\\(\\d+(?:,\\d+)?\\))?"
    + "(?![\\p{L}\\p{N}_/\\\\])", "gu");
  const RE_CODE_PATH = /^[^\s\u0000*?|<>{}=;$][^\n\u0000*?|<>{}=;$]*$/; // `Core/Foo.cs:42`, `My Folder/a.txt` (after &…; is undone)

  // inline: escape first, then code/links/bold/italic — operate on the escaped string. Generated tags with
  // attributes and inline code are parked behind \0N\0 placeholders, so the emphasis regexes never see them
  // (they used to pair the "_" of a URL with the one in target="_blank" and break the link).
  function renderInline(raw, opts) {
    opts = opts || {};
    const refs = opts.refs !== false;
    const held = [];
    const hold = (html) => "\u0000" + (held.push(html) - 1) + "\u0000";
    let s = escapeHtml(raw).replace(/\u0000/g, "");
    s = s.replace(/(?<!`)(`+)(?!`)([^\u0000]*?[^`\u0000])\1(?!`)/g, (m, ticks, c) => {
      const code = ticks.length > 1 ? c.replace(/^ (.*) $/, "$1") : c;
      const plain = unescapeHtml(code);
      const isRef = refs && plain.length < 300 && /[\\/.]/.test(plain) && RE_CODE_PATH.test(plain);
      return hold('<code class="inline"' + (isRef ? ' data-ref="' + code + '"' : "") + ">" + code + "</code>");
    });
    // links [text](url), [text](<path with spaces>) — the target is escaped already; strip quotes for href safety
    s = s.replace(/\[([^\]]+)\]\((?:&lt;([^\n\u0000]+?)&gt;|([^)\s]+))\)/g, (m, t, spaced, u) => {
      const target = (spaced || u).replace(/&quot;/g, "").replace(/&#39;/g, spaced ? "&#39;" : "");
      if (target.indexOf("\u0000") >= 0) return m;
      if (/^(https?:\/\/|mailto:)/i.test(target))
        return hold('<a href="' + target + '" target="_blank" rel="noopener noreferrer">') + t + hold("</a>");
      // any other target keeps the text only; a file in the workspace becomes a link once the host confirms it
      const isRef = refs && (/^file:/i.test(target) || !/^[a-z][a-z0-9+.-]+:/i.test(target)) && target[0] !== "#";
      return hold('<span title="' + target + '"' + (isRef ? ' data-link="1" data-ref="' + target + '"' : "") + ">")
        + t + hold("</span>");
    });
    if (refs) s = s.replace(RE_PATH, (m) => hold('<span data-ref="' + m + '">' + m + "</span>"));
    s = s.replace(RE_BOLD, "<strong>$1</strong>")
      .replace(RE_ITALIC_STAR, "<em>$1</em>")
      .replace(RE_ITALIC_LINE, "<em>$1</em>");
    // line breaks: every one in a prompt; in an answer only a hard one ("  " or "\" at the end of the line)
    s = opts.user ? s.replace(/\n/g, "<br>") : s.replace(/(?: {2,}|\\)\n/g, "<br>");
    // a label can contain held code, which is inserted after its link tag → resolve until none is left
    for (let n = 0; n < 3 && s.indexOf("\u0000") >= 0; n++) s = s.replace(/\u0000(\d+)\u0000/g, (m, idx) => held[Number(idx)]);
    return s;
  }

  function unescapeHtml(s) {
    return s.replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, "&");
  }

  // ---- file links: "Core/Foo.cs:42" in an answer opens in the editor --------------------------------------------
  // The page only collects candidates ([data-ref]); the host checks which exist (files.resolve → files.resolved) and
  // only those become links. What is missing is asked for once more when the turn ends — Claude names a file before it
  // creates it.
  const fileRefs = {
    cwd: null, hits: new Map(), // text → { path, line, column, isDir }, valid for one workspace
    queue: [], timer: 0, seq: 0,
    asked: new Map(),           // request id → elements
    missing: [],                // elements without a hit so far (this turn)
  };

  function queueFileRefs(root) {
    const els = root.querySelectorAll("[data-ref]");
    if (!els.length) return;
    if (fileRefs.cwd !== state.cwd) { fileRefs.cwd = state.cwd; fileRefs.hits.clear(); fileRefs.missing = []; }
    Array.prototype.forEach.call(els, (node) => {
      const hit = fileRefs.hits.get(fileRefText(node));
      if (hit) linkFileRef(node, hit); else fileRefs.queue.push(node);
    });
    if (fileRefs.queue.length && !fileRefs.timer) fileRefs.timer = setTimeout(() => askFileRefs(false), 40);
  }

  function fileRefText(node) {
    const ref = node.dataset.ref;
    if (!node.dataset.link || ref.indexOf("%") < 0) return ref;
    try { return decodeURIComponent(ref); } catch (e) { return ref; }
  }

  function askFileRefs(refresh) {
    fileRefs.timer = 0;
    const nodes = fileRefs.queue;
    fileRefs.queue = [];
    for (let i = 0; i < nodes.length; i += 400) {
      const chunk = nodes.slice(i, i + 400);
      const id = ++fileRefs.seq;
      fileRefs.asked.set(id, chunk);
      post("files.resolve", { id, refresh, refs: Array.from(new Set(chunk.map(fileRefText))) });
    }
  }

  function onFilesResolved(m) {
    const nodes = fileRefs.asked.get(m.id) || [];
    fileRefs.asked.delete(m.id);
    const hits = m.hits || {};
    nodes.forEach((node) => {
      const text = fileRefText(node);
      const hit = Object.prototype.hasOwnProperty.call(hits, text) ? hits[text] : null;
      if (hit) { fileRefs.hits.set(text, hit); linkFileRef(node, hit); }
      else if (node.isConnected && !node.dataset.asked) fileRefs.missing.push(node);
    });
    if (fileRefs.missing.length > 500) fileRefs.missing.splice(0, fileRefs.missing.length - 500);
  }

  function retryMissingFileRefs() {
    const nodes = fileRefs.missing.filter((n) => n.isConnected);
    fileRefs.missing = [];
    if (!nodes.length) return;
    nodes.forEach((n) => { n.dataset.asked = "1"; });
    fileRefs.queue = fileRefs.queue.concat(nodes);
    askFileRefs(true);
  }

  function linkFileRef(node, hit) {
    if (node.parentElement && node.parentElement.closest("a, .file-link")) return; // the label of a link
    node.classList.add("file-link");
    node.setAttribute("role", "link");
    node.tabIndex = 0;
    node.title = hit.path + (hit.line ? ":" + hit.line : "") + (hit.isDir ? "\nOpen the folder" : "\n" + openInLabel());
    node.fileHit = hit;
  }

  function openFileLink(ev) {
    const link = ev.target.closest ? ev.target.closest(".file-link") : null;
    if (!link || !link.fileHit) return;
    if (ev.type === "keydown" && ev.key !== "Enter") return;
    if (ev.type === "click" && String(window.getSelection())) return; // selecting text is no click
    ev.preventDefault();
    ev.stopPropagation(); // the card around it stays as it is
    const hit = link.fileHit;
    post("editor.openFile", { path: hit.path, line: hit.line || 0, column: hit.column || 0 });
  }
  document.addEventListener("click", openFileLink, true);
  document.addEventListener("keydown", openFileLink, true);

  function buildCodeBlock(lang, code) {
    const block = el("div", "code-block");
    const head = el("div", "code-head");
    head.appendChild(el("span", "code-lang", lang || "text"));
    const copyBtn = el("button", "code-btn", "Copy");
    copyBtn.addEventListener("click", () => {
      copyText(code);
      copyBtn.textContent = "Copied";
      setTimeout(() => (copyBtn.textContent = "Copy"), 1200);
    });
    const insertBtn = el("button", "code-btn", "Insert into editor");
    insertBtn.addEventListener("click", () => post("editor.insert", { text: code }));
    head.appendChild(copyBtn);
    if (hasEditor) head.appendChild(insertBtn);
    block.appendChild(head);
    const pre = el("pre");
    pre.innerHTML = highlight(code, lang);   // highlight builds escaped, tokenized HTML
    block.appendChild(pre);
    return block;
  }

  // Single clipboard entry point. NOTE: there used to be a second `copyText` further down which,
  // because function declarations hoist and the last wins, silently shadowed this one for EVERY call
  // site — and its fallback was a bare execCommand("copy") with nothing selected, i.e. a no-op. Keep
  // exactly one declaration so the textarea fallback below stays reachable.
  function copyText(text) {
    if (!text) return;
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).catch(() => fallbackCopy(text));
      } else {
        fallbackCopy(text);
      }
    } catch (_) {
      fallbackCopy(text);
    }
  }
  function fallbackCopy(text) {
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    ta.select();
    try { document.execCommand("copy"); } catch (e) {}
    document.body.removeChild(ta);
  }

  // -------------------------------------------------------------------------
  // Lightweight syntax highlighter — escapes input, emits token spans
  // Generic for js/ts/csharp/json/bash and similar.
  // -------------------------------------------------------------------------
  const KEYWORDS = {
    js: "var let const function return if else for while do switch case break continue new class extends super this typeof instanceof in of try catch finally throw await async yield import export from default null true false undefined delete void",
    ts: "var let const function return if else for while do switch case break continue new class extends super this typeof instanceof in of try catch finally throw await async yield import export from default null true false undefined interface type enum implements public private protected readonly as namespace",
    csharp: "using namespace class struct interface enum public private protected internal static void var int string bool double float decimal long short byte char object new return if else for foreach while do switch case break continue try catch finally throw async await this base null true false get set partial override virtual abstract sealed readonly const",
    json: "true false null",
    bash: "if then else elif fi for while do done case esac function in return export local echo cd ls cat grep sed awk source exit set unset",
  };

  function highlight(code, lang) {
    const l = (lang || "").toLowerCase();
    let key = "js";
    if (l.indexOf("ts") === 0 || l === "typescript") key = "ts";
    else if (l === "cs" || l === "csharp" || l === "c#") key = "csharp";
    else if (l === "json") key = "json";
    else if (l === "bash" || l === "sh" || l === "shell" || l === "zsh") key = "bash";
    else if (l === "js" || l === "javascript" || l === "jsx" || l === "") key = "js";

    const kw = new Set((KEYWORDS[key] || KEYWORDS.js).split(/\s+/));
    let out = "";
    let i = 0;
    const n = code.length;

    const emit = (cls, text) => {
      const esc = escapeHtml(text);
      out += cls ? '<span class="' + cls + '">' + esc + "</span>" : esc;
    };

    while (i < n) {
      const ch = code[i];
      // line comments // or #
      if (ch === "/" && code[i + 1] === "/") {
        let j = i; while (j < n && code[j] !== "\n") j++;
        emit("tok-com", code.slice(i, j)); i = j; continue;
      }
      if (ch === "#" && key === "bash") {
        let j = i; while (j < n && code[j] !== "\n") j++;
        emit("tok-com", code.slice(i, j)); i = j; continue;
      }
      // block comments /* */
      if (ch === "/" && code[i + 1] === "*") {
        let j = i + 2; while (j < n && !(code[j] === "*" && code[j + 1] === "/")) j++;
        j = Math.min(n, j + 2);
        emit("tok-com", code.slice(i, j)); i = j; continue;
      }
      // strings
      if (ch === '"' || ch === "'" || ch === "`") {
        const q = ch; let j = i + 1;
        while (j < n && code[j] !== q) { if (code[j] === "\\") j++; j++; }
        j = Math.min(n, j + 1);
        emit("tok-str", code.slice(i, j)); i = j; continue;
      }
      // numbers
      if (/[0-9]/.test(ch)) {
        let j = i; while (j < n && /[0-9._xXa-fA-F]/.test(code[j])) j++;
        emit("tok-num", code.slice(i, j)); i = j; continue;
      }
      // identifiers / keywords
      if (/[A-Za-z_$]/.test(ch)) {
        let j = i; while (j < n && /[A-Za-z0-9_$]/.test(code[j])) j++;
        const word = code.slice(i, j);
        if (kw.has(word)) emit("tok-kw", word);
        else if (code[j] === "(") emit("tok-fn", word);
        else emit(null, word);
        i = j; continue;
      }
      // default char
      emit(null, ch); i++;
    }
    return out;
  }

  // -------------------------------------------------------------------------
  // Icons
  // -------------------------------------------------------------------------
  function svg(inner, attrs) {
    const a = Object.assign({ viewBox: "0 0 24 24", width: 14, height: 14, fill: "none", stroke: "currentColor", "stroke-width": 1.8, "stroke-linecap": "round", "stroke-linejoin": "round" }, attrs || {});
    const NS = "http://www.w3.org/2000/svg";
    const s = document.createElementNS(NS, "svg");
    for (const k in a) s.setAttribute(k, a[k]);
    s.innerHTML = inner;
    s.setAttribute("aria-hidden", "true");
    return s;
  }
  function iconCheck() { return svg('<path d="M5 13l4 4L19 7"/>', { class: "status-ok", width: 14, height: 14, "stroke-width": 2.2 }); }
  function iconCross() { return svg('<path d="M6 6l12 12M18 6L6 18"/>', { class: "status-err", width: 14, height: 14, "stroke-width": 2.2 }); }
  function iconStop() { return svg('<rect x="7" y="7" width="10" height="10" rx="1.5" fill="currentColor"/>', { width: 13, height: 13 }); }
  function iconStopped() { return svg('<rect x="6.5" y="6.5" width="11" height="11" rx="2"/>', { class: "status-stopped", width: 14, height: 14, "stroke-width": 2.2 }); }
  function iconTrash() { return svg('<path d="M4 7h16M9 7V5a1 1 0 011-1h4a1 1 0 011 1v2M6 7l1 13a1 1 0 001 1h8a1 1 0 001-1l1-13"/>', { width: 14, height: 14, "stroke-width": 1.8 }); }
  function iconArchive() { return svg('<rect x="3" y="4" width="18" height="5" rx="1"/><path d="M5 9v10a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V9M10 13h4"/>', { width: 14, height: 14, "stroke-width": 1.8 }); }
  // two offset sheets — the conventional "copy" glyph
  function iconCopy() { return svg('<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M14 5.5A1.5 1.5 0 0012.5 4H6a2 2 0 00-2 2v6.5A1.5 1.5 0 005.5 14"/>', { width: 13, height: 13 }); }
  // counter-clockwise arrow — "rewind to here"
  function iconRewind() { return svg('<path d="M4 5v6h6"/><path d="M4.5 11a8 8 0 1 1 2.3 7"/>', { width: 13, height: 13 }); }
  function toolIcon(name) {
    // MCP tools (mcp__server__Tool) get one consistent "plug" icon — the substring heuristic
    // below would otherwise misclassify them by their long names (e.g. "...ManageEditor" → edit).
    if (isMcpTool(name)) {
      const wrapMcp = el("span", "tool-icon");
      wrapMcp.appendChild(svg('<path d="M9 8V4M15 8V4M6 8h12v4a6 6 0 0 1-12 0z"/><path d="M12 18v3"/>', { width: 14, height: 14 }));
      return wrapMcp;
    }
    const n = (name || "").toLowerCase();
    let path = '<path d="M4 6h16M4 12h16M4 18h10"/>'; // default lines
    if (n.indexOf("read") >= 0) path = '<path d="M4 5h12l4 4v10H4z"/><path d="M16 5v4h4"/>';
    else if (n.indexOf("bash") >= 0 || n.indexOf("shell") >= 0) path = '<path d="M5 7l4 4-4 4M12 17h7"/>';
    else if (n.indexOf("grep") >= 0 || n.indexOf("search") >= 0) path = '<circle cx="11" cy="11" r="6"/><path d="M21 21l-4-4"/>';
    else if (n.indexOf("edit") >= 0 || n.indexOf("write") >= 0) path = '<path d="M4 20h4L18 10l-4-4L4 16z"/>';
    const wrap = el("span", "tool-icon");
    wrap.appendChild(svg(path, { width: 14, height: 14 }));
    return wrap;
  }

  function prettyJson(v) {
    if (v == null) return "";
    if (typeof v === "string") return v;
    try { return JSON.stringify(v, null, 2); } catch (e) { return String(v); }
  }

  function cssEscape(s) { return String(s).replace(/["\\]/g, "\\$&"); }

  // -------------------------------------------------------------------------
  // Auto-scroll (§5.2 / §7)
  // -------------------------------------------------------------------------
  // tab.atBottom = "the view follows the conversation". Kept as a flag instead of being measured when content
  // arrives: a viewport that just got smaller (longer prompt, a bar above the composer, tool window resized) is
  // off the bottom although nobody scrolled. Only scrolling — or content that changed by itself — updates it.
  let viewHeight = transcript.clientHeight, viewWidth = transcript.offsetWidth; // as of the last resize callback
  let lastScrollTop = 0;
  function measureAtBottom() {
    return transcript.scrollHeight - transcript.scrollTop - transcript.clientHeight < 40;
  }
  /** Takes over a scroll of the user into the flag (the scroll event itself can still be pending). */
  function syncPinned() {
    const up = transcript.scrollTop < lastScrollTop - 1;
    lastScrollTop = transcript.scrollTop;
    // the viewport changed but onTranscriptResize did not run yet: leave the decision to that one, unless the
    // user really scrolled up
    if (up || (transcript.clientHeight === viewHeight && transcript.offsetWidth === viewWidth))
      activeTab.atBottom = measureAtBottom();
  }
  function isNearBottom() {
    if (isActiveTab() && transcript.scrollTop !== lastScrollTop) syncPinned();
    return T.atBottom;
  }
  function pinToBottom() {
    transcript.scrollTop = transcript.scrollHeight;
    lastScrollTop = transcript.scrollTop;
  }
  function scrollToBottom(force) {
    T.atBottom = true;
    if (!isActiveTab()) return; // applied when the tab is shown again
    pinToBottom();
    showJumpPill(false);
    // re-pin after layout settles (markdown re-render, code highlight, fonts, table reflow,
    // or the working rocket being added/removed can change height in the same frame)
    const tab = T;
    requestAnimationFrame(() => {
      if (tab !== activeTab) return; // switched away in the meantime
      tab.atBottom = true;
      pinToBottom();
      showJumpPill(false);
    });
  }
  function showJumpPill(show) { jumpPill.hidden = !show; }

  /// The pill's visibility is a pure function of scroll position: it is there whenever the view is not
  /// at the bottom, whether or not anything new arrived. (It used to be shown ONLY by appendNode, so
  /// scrolling up by hand never revealed it and it vanished for good once the turn went quiet.)
  function updateJumpPill() {
    if (!isActiveTab()) return;
    showJumpPill(!measureAtBottom());
    updateApprovalPill();
  }

  // ---- open approvals: a pill while one is out of view, Ctrl+. to go there, single keys to answer ----------------
  // The keys work only after jumping to the card (.key-focus) — never while typing, and a click on a card does not
  // turn them on: an "a" must not approve anything by accident.
  const approvalPill = el("button", "jump-pill approval-pill");
  approvalPill.type = "button";
  approvalPill.hidden = true;
  approvalPill.title = "Go to it (Ctrl+.)";
  approvalPill.addEventListener("click", () => goToApproval());
  jumpPill.parentNode.appendChild(approvalPill);

  function openApprovals(tab) {
    return Array.prototype.slice.call(tab.inner.querySelectorAll(
      ".perm-card:not(.decided):not(.expired), .q-card:not(.answered)"));
  }

  function updateApprovalPill() {
    const cards = activeTab && activeTab.pendingPermissions.size ? openApprovals(activeTab) : [];
    const view = transcript.getBoundingClientRect();
    const hidden = cards.filter((card) => {
      const buttons = (card.querySelector(".perm-actions, .q-actions") || card).getBoundingClientRect();
      return buttons.bottom > view.bottom + 4 || buttons.top < view.top - 4;
    });
    approvalPill.hidden = !hidden.length;
    if (hidden.length) approvalPill.textContent = hidden.length === 1 ? "Claude needs your answer" : hidden.length + " answers needed";
  }

  function goToApproval() {
    let cards = openApprovals(activeTab);
    if (!cards.length) {
      const other = tabs.find((tab) => tab !== activeTab && openApprovals(tab).length);
      if (!other) return;
      selectTab(other);
      cards = openApprovals(other);
    }
    const at = cards.findIndex((card) => card.contains(document.activeElement));
    focusApproval(cards[(at + 1) % cards.length]); // again = the next one
  }

  function focusApproval(card) {
    card.scrollIntoView({ block: card.offsetHeight < transcript.clientHeight ? "center" : "end" });
    if (card.classList.contains("q-card")) {
      const first = card.querySelector(".q-body").querySelector("button:not(:disabled), input, textarea"); // not the ✕
      if (first) first.focus({ preventScroll: true });
      return;
    }
    if (!card.querySelector(".perm-keys")) {
      const has = (key) => card.querySelector('.perm-actions [data-key="' + key + '"]');
      card.appendChild(el("div", "perm-keys", [has("a") && "A " + has("a").textContent.toLowerCase(), has("A") && "Shift+A always",
        has("o") && "O open in editor", has("r") && "R reject", has("w") && "W reject with a reason", "Esc back"].filter(Boolean).join(" · ")));
    }
    card.classList.add("key-focus");
    card.tabIndex = -1;
    card.focus({ preventScroll: true });
    const leave = (e) => {
      if (card.contains(e.relatedTarget)) return;
      card.removeEventListener("focusout", leave);
      card.classList.remove("key-focus");
      card.removeAttribute("tabindex");
    };
    card.addEventListener("focusout", leave);
  }

  document.addEventListener("keydown", (e) => {
    if (openModalEl || e.repeat) return;
    if (e.ctrlKey && !e.shiftKey && !e.altKey && e.key === ".") { e.preventDefault(); goToApproval(); return; }
    const step = e.ctrlKey && !e.shiftKey && !e.altKey ? (e.key === "PageDown" ? 1 : e.key === "PageUp" ? -1 : 0) : 0;
    const digit = e.altKey && !e.ctrlKey && !e.shiftKey ? /^Digit([0-9])$/.exec(e.code) : null;
    if (step || digit) {
      e.preventDefault();
      const shown = visibleTabs();
      selectTab(step ? shown[(shown.indexOf(activeTab) + step + shown.length) % shown.length] : shown[(Number(digit[1]) + 9) % 10]); // 0 = the tenth
      return;
    }
    const card = e.target.closest ? e.target.closest(".perm-card.key-focus") : null;
    if (!card || e.ctrlKey || e.altKey || e.metaKey || /^(INPUT|TEXTAREA)$/.test(e.target.tagName)) return;
    if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); input.focus(); return; }
    if (e.key.length !== 1) return;
    const btn = card.querySelector('.perm-actions [data-key="' + cssEscape(e.key) + '"]');
    if (!btn) return;
    e.preventDefault();
    const tab = activeTab;
    btn.click();
    if (!card.classList.contains("decided") || activeTab !== tab) return; // a popover or the editor opened
    const next = openApprovals(tab)[0];
    if (next) focusApproval(next); else input.focus();
  }, true);

  function onTranscriptScroll() {
    syncPinned();
    updateJumpPill();
  }
  function onTranscriptResize() {
    const viewChanged = transcript.clientHeight !== viewHeight || transcript.offsetWidth !== viewWidth;
    viewHeight = transcript.clientHeight;
    viewWidth = transcript.offsetWidth;
    if (!activeTab) return;
    if (viewChanged && activeTab.atBottom) pinToBottom();
    else activeTab.atBottom = measureAtBottom(); // content only (e.g. the user expanded a card): don't move the view
    updateJumpPill();
  }

  // -------------------------------------------------------------------------
  // Find in chat (Ctrl+F) — replaces the browser's find bar: that one is a window of its own, and inside Visual Studio
  // it kept the keyboard for good once you clicked elsewhere while it was open. This one is part of the page.
  // Marks matches with the CSS Custom Highlight API, so the transcript's DOM stays untouched while it streams.
  // Searches what is visible, like the browser does: the content of collapsed cards is not found.
  // -------------------------------------------------------------------------
  const findBar = $("find-bar");
  const findInput = $("find-input");
  const findCount = $("find-count");
  const FIND_MAX = 5000;
  const FIND_BLOCKS = "p,li,pre,div,td,th,h1,h2,h3,h4,h5,h6,blockquote,summary,button,ul,ol,table";
  const findObserver = new MutationObserver(() => {
    // the transcript changed (streaming, a card folded, another chat loaded) — not on every token
    if (!find.timer) find.timer = setTimeout(() => { find.timer = null; if (find.open) refreshFind(); }, 400);
  });

  function openFind() {
    closeAllOverlays();
    const sel = String(window.getSelection() || "").trim();
    if (sel && sel.length <= 100 && !/[\r\n]/.test(sel)) findInput.value = sel;
    if (!find.open) {
      find.open = true;
      findBar.hidden = false;
      findObserver.observe(transcript, { childList: true, characterData: true, subtree: true, attributes: true, attributeFilter: ["class", "hidden", "open"] });
    }
    findInput.focus();
    findInput.select();
    search();
  }

  function closeFind() {
    if (!find.open) return;
    const hadFocus = findBar.contains(document.activeElement);
    find.open = false;
    findBar.hidden = true;
    findObserver.disconnect();
    clearTimeout(find.timer);
    find.timer = null;
    find.matches = [];
    find.at = -1;
    paintFind();
    if (hadFocus) (input.disabled ? transcript : input).focus({ preventScroll: true });
  }

  /** The matches of the query as Ranges, in document order. Text is joined across inline elements (syntax colors, bold). */
  function collectMatches(query) {
    const ranges = [];
    if (!query.trim() || !activeTab) return ranges;
    const parts = []; // { node, start }
    let text = "";
    let block = null;
    const visible = new Map();
    const walker = document.createTreeWalker(activeTab.inner, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT, {
      acceptNode: (n) => n.nodeType === 3 ? NodeFilter.FILTER_ACCEPT
        : n.tagName === "BR" ? NodeFilter.FILTER_ACCEPT
        : /^(svg|TEXTAREA|SCRIPT|STYLE)$/.test(n.tagName) || n.hidden ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_SKIP,
    });
    while (walker.nextNode()) {
      const n = walker.currentNode;
      if (n.nodeType !== 3) { text += "\n"; continue; }
      if (!n.data) continue;
      const parent = n.parentElement;
      let info = visible.get(parent);
      if (!info) {
        info = { shown: parent.checkVisibility({ opacityProperty: true, visibilityProperty: true }), block: parent.closest(FIND_BLOCKS) };
        visible.set(parent, info);
      }
      if (!info.shown) continue;
      if (info.block !== block) { text += "\n"; block = info.block; } // no match across paragraphs
      parts.push({ node: n, start: text.length });
      text += n.data;
    }
    const pattern = new RegExp(query.replace(/[.*+?^${}()|[\]\\]/g, "\\$&").replace(/[ \u00a0]+/g, "[ \\u00a0\\t]+"), "gi");
    let p = 0;
    const partAt = (pos) => { while (p + 1 < parts.length && parts[p + 1].start <= pos) p++; return parts[p]; };
    for (let m; ranges.length < FIND_MAX && (m = pattern.exec(text));) {
      const from = partAt(m.index);
      const to = partAt(m.index + m[0].length - 1);
      const range = document.createRange();
      range.setStart(from.node, m.index - from.start);
      range.setEnd(to.node, m.index + m[0].length - to.start);
      ranges.push(range);
    }
    return ranges;
  }

  /** The query changed: go to the first match from where the user is looking (or from the current match) on. */
  function search() {
    const current = find.matches[find.at];
    const from = current && current.startContainer.isConnected && !current.collapsed
      ? current.getBoundingClientRect().top : transcript.getBoundingClientRect().top;
    find.matches = collectMatches(findInput.value);
    let lo = 0, hi = find.matches.length; // matches are in reading order → binary search instead of measuring all
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if (find.matches[mid].getBoundingClientRect().top < from - 1) lo = mid + 1; else hi = mid;
    }
    find.at = Math.min(lo, find.matches.length - 1);
    paintFind();
    revealMatch();
  }

  /** The transcript changed under the search: same query, same match, and the view stays where it is. */
  function refreshFind() {
    const current = find.matches[find.at];
    const node = current && current.startContainer, offset = current && current.startOffset;
    find.matches = collectMatches(findInput.value);
    const same = current ? find.matches.findIndex((r) => r.startContainer === node && r.startOffset === offset) : -1;
    find.at = same >= 0 ? same : Math.min(Math.max(find.at, 0), find.matches.length - 1);
    paintFind();
  }

  function stepFind(step) {
    if (!find.open) { openFind(); return; }
    if (find.timer) { clearTimeout(find.timer); find.timer = null; refreshFind(); }
    const n = find.matches.length;
    if (!n) return;
    find.at = (find.at + step + n) % n;
    paintFind();
    revealMatch();
  }

  function paintFind() {
    const n = find.matches.length;
    const query = find.open && !!findInput.value.trim();
    findCount.textContent = !query ? "" : n ? (find.at + 1) + "/" + n + (n >= FIND_MAX ? "+" : "") : "No results";
    findCount.classList.toggle("none", query && !n);
    $("find-prev").disabled = $("find-next").disabled = !n;
    if (!window.Highlight || !CSS.highlights) return;
    CSS.highlights.delete("chat-find");
    CSS.highlights.delete("chat-find-current");
    if (!n) return;
    CSS.highlights.set("chat-find", new Highlight(...find.matches));
    const current = new Highlight(find.matches[find.at]);
    current.priority = 1;
    CSS.highlights.set("chat-find-current", current);
  }

  /** Scrolls the current match into view — also inside a card that scrolls itself. */
  function revealMatch() {
    const range = find.matches[find.at];
    if (!range) return;
    for (let box = range.startContainer.parentElement; box; box = box.parentElement) {
      const scrolls = box === transcript || (box !== activeTab.inner && (box.scrollHeight > box.clientHeight + 1 || box.scrollWidth > box.clientWidth + 1)
        && /auto|scroll/.test(getComputedStyle(box).overflow));
      if (scrolls) {
        const r = range.getBoundingClientRect(), b = box.getBoundingClientRect();
        // the bar covers the top right corner of the transcript
        const top = b.top + (box === transcript ? 56 : 4);
        if (r.top < top || r.bottom > b.bottom - 8) box.scrollTop += (r.top + r.bottom) / 2 - (b.top + b.bottom) / 2;
        if (r.left < b.left || r.right > b.right) box.scrollLeft += (r.left + r.right) / 2 - (b.left + b.right) / 2;
      }
      if (box === transcript) break;
    }
  }

  findInput.addEventListener("input", search);
  findInput.addEventListener("keydown", (e) => {
    if (e.key === "Enter" && !e.isComposing) { e.preventDefault(); stepFind(e.shiftKey ? -1 : 1); }
  });
  $("find-prev").addEventListener("click", () => stepFind(-1));
  $("find-next").addEventListener("click", () => stepFind(1));
  $("find-close").addEventListener("click", closeFind);
  // a click on a button leaves the caret in the field
  findBar.addEventListener("mousedown", (e) => { if (e.target !== findInput) e.preventDefault(); });

  // Always taken from the browser (Ctrl+F, F3, Ctrl+G would open its own bar) — also where there is nothing to search.
  window.addEventListener("keydown", (e) => {
    const ctrl = e.ctrlKey && !e.altKey && !e.metaKey;
    const key = e.key.toLowerCase();
    const opens = ctrl && !e.shiftKey && key === "f";
    const steps = (key === "f3" && !e.ctrlKey && !e.altKey) || (ctrl && key === "g");
    const covered = !!openModalEl || !!loginUi || !!lightboxEl || !!document.querySelector(".manage-sheet");
    if (opens || steps) {
      e.preventDefault();
      e.stopPropagation();
      if (covered) return;
      if (opens) openFind(); else stepFind(e.shiftKey ? -1 : 1);
    } else if (key === "escape" && find.open && !covered
        && (findBar.contains(e.target) || !(openOverlay || slashAutocompleteOpen || atAutoOpen))) {
      e.preventDefault();
      e.stopPropagation();
      closeFind(); // from anywhere: the bar never holds on to anything
    }
  }, true);

  transcript.addEventListener("scroll", onTranscriptScroll);
  jumpPill.addEventListener("click", () => scrollToBottom(true));

  // Scroll events alone are not enough: the transcript can grow or shrink with no scroll at all —
  // streaming text, the markdown re-render at assistantEnd, a tool card expanding/collapsing, the
  // working rocket coming and going — and resizing the tool window changes the viewport height.
  // Both can move the view off (or back to) the bottom silently. `.jump-pill` is position:absolute,
  // so toggling it cannot resize the observed elements → no observer feedback loop.
  if (window.ResizeObserver) {
    jumpPillRo = new ResizeObserver(onTranscriptResize);
    tabs.forEach((tab) => jumpPillRo.observe(tab.inner)); // content height (new tabs observe theirs in createTab)
    jumpPillRo.observe(transcript);      // viewport height
  }

  // -------------------------------------------------------------------------
  // Composer: send / stop / keyboard
  // -------------------------------------------------------------------------
  function isTurnActive() {
    // a turn is running while it works or waits for a permission decision (the CLI process is alive)
    return state.status === "working" || state.status === "waiting-permission";
  }
  /** The composer text of the tab in context (the input for the active tab, the saved text otherwise). */
  function composerText() {
    if (isActiveTab()) return input.value;
    return T.composer ? T.composer.text : "";
  }
  function hasPromptContent() {
    // text OR an attachment — a screenshot alone is a valid prompt
    return composerText().trim().length > 0 || state.attachments.length > 0;
  }
  function canSend() {
    // A pending post-turn edit review no longer blocks the next prompt: the host keeps collecting the
    // changes of the following turns into the same list (cumulative against the first baseline).
    if (T.elsewhere) return false;
    if (state.remoteActive) return hasPromptContent() && remoteCanPrompt() && !T.remoteSend && !remoteSlashLocked();
    return hasPromptContent() && !isTurnActive();
  }
  /** The remote session takes prompts from the panel (background variant — remote.state canPrompt). */
  function remoteCanPrompt() { return !!(state.remoteActive && T.remoteMsg && T.remoteMsg.canPrompt); }
  /** Remote Control is active and the composer holds a slash command: those act on the local session, so they are
      locked like the "/" button (the text stays in the input). */
  function remoteSlashLocked() { return !!(state.remoteActive && slashMatches(composerText()).length); }
  function canQueue() {
    return hasPromptContent() && !state.remoteActive && isTurnActive() && !state.queued;
  }
  function updateTurnLocks() {
    if (!isActiveTab()) return;
    // while a turn runs, Claude may be editing the very files under review — no Keep/Discard/Finish then
    turnReviewEl.classList.toggle("locked", isTurnActive());
  }
  // The send button has three faces: Send (idle), Queue (a turn runs — the prompt waits for its end) and
  // ✕ (a prompt is queued — click to take it back). Stop lives in the working indicator in the transcript.
  function updateSendEnabled() {
    renderTabStrip(); // status markers follow every status change
    if (!isActiveTab()) return;
    if (state.remoteActive) { updateRemoteSendFace(); return; }
    queueHint.textContent = QUEUE_HINT_TEXT;
    queueHint.title = QUEUE_HINT_TITLE;
    input.placeholder = T.promptSuggestion ? "" : defaultPlaceholder;
    input.readOnly = !!state.queued; // a remote prompt may have left it read-only
    composer.classList.toggle("queued", !!state.queued);
    const active = isTurnActive();
    sendBtn.classList.toggle("queue", active && !state.queued);
    sendBtn.classList.toggle("unqueue", state.queued);
    let title;
    if (state.queued) {
      sendBtn.disabled = false;
      title = "Cancel the queued prompt — it stays in the input (Esc)";
    } else if (active) {
      sendBtn.disabled = !canQueue();
      title = "Queue — sends as soon as Claude is done (Enter)";
    } else {
      sendBtn.disabled = !canSend();
      title = "Send";
    }
    sendBtn.title = title;
    sendBtn.setAttribute("aria-label", title);
    updateStopTitle();
    queueHint.hidden = !state.queued;
    if (T.elsewhere) {
      queueHint.textContent = "Claude is working in this chat in another window";
      queueHint.title = "You can continue here as soon as it is done there. What you write stays in the input.";
      queueHint.hidden = false;
    }
  }

  // ── Prompt queue: one prompt written during a turn, sent by itself when the turn ends ──
  function setQueued(on) {
    state.queued = !!on;
    if (!isActiveTab()) return;
    input.readOnly = state.queued; // the queued text is what will be sent — ✕ / Esc to edit it again
    composer.classList.toggle("queued", state.queued);
    updateSendEnabled();
  }
  function queuePrompt() {
    if (!canQueue()) return;
    closeSlashAutocomplete();
    closeAtAutocomplete();
    setQueued(true);
  }
  // Something else changes the composer (an attachment, text from the editor's context menu): the queued
  // prompt is no longer the one the user armed — un-queue it, they queue again when it's ready.
  function unqueueForEdit() {
    if (state.queued) setQueued(false);
  }
  // The running turn ended (status left working/waiting-permission). A normal end sends the queued prompt;
  // after Stop or an error it stays in the input — sending on would rarely be what the user wants then.
  function sendQueuedPrompt(endState) {
    const stopped = T.stopRequested;
    T.stopRequested = false;
    if (!state.queued) return;
    setQueued(false);
    if (stopped || endState === "error") {
      showNotify({
        level: stopped ? "info" : "warning",
        message: (stopped ? "Stopped" : "The turn ended with an error")
          + " — your queued prompt was not sent. It is still in the input.",
        autoClose: 8000,
      });
      return;
    }
    // after the rest of this status update (finalized cards, locks) — then exactly like pressing Send
    // (in the tab whose turn ended — it may be in the background by now)
    const tab = T;
    setTimeout(() => inTab(tab, sendPrompt), 0);
  }

  function sendPrompt() {
    if (!canSend()) return;
    if (state.remoteActive) { sendRemotePrompt(); return; }
    if (composerSlash()) { sendSlashFromComposer(); return; }
    collapseRewoundRuns(false); // the conversation moves on → fold away what a rewind discarded
    const text = composerText();
    const attachments = state.attachments.slice();
    // also surface the auto-attached active editor file (host appends it as an @-reference),
    // so the sent bubble reflects exactly what was sent — matching the host-persisted record
    const display = attachments.slice();
    const af = state.activeFile;
    if (af && af.name && af.optionEnabled && af.enabled) {
      const name = af.name + (af.lines ? ":" + af.lines : "");
      if (!display.some((a) => a.path && af.path && a.path === af.path))
        display.push({ name, path: af.path });
    }
    renderUserMessage(text, display);
    scrollToBottom(); // the user just sent → always pin to bottom (even after a long prompt)
    maybeHintParallelTurns();
    post("prompt.send", { text, attachments: attachments.length ? attachments : undefined });
    setPromptSuggestion("");
    state.attachments = [];
    if (!isActiveTab()) { // a queued prompt of a background tab went out — its saved composer is empty now
      T.composer = null;
      return;
    }
    input.value = "";
    renderAttachments();
    autoGrow();
    updateSendEnabled();
  }

  // A slash command picked while a turn runs waits in the composer like a queued prompt. Enter / the end of the turn
  // then runs it (slash.run) instead of sending its text as a prompt — as long as the text is still that command.
  function composerSlash() {
    return T.slashCommand && composerText().trim() === T.slashCommand ? T.slashCommand : "";
  }
  function sendSlashFromComposer() {
    const command = T.slashCommand;
    T.slashCommand = "";
    if (isActiveTab()) { input.value = ""; autoGrow(); }
    else T.composer = null;
    post("slash.run", { command });
    updateSendEnabled();
  }

  // Two tabs work in the same workspace at once: they can change the same files — say so once per window.
  let parallelHintShown = false;
  function maybeHintParallelTurns() {
    if (parallelHintShown || !tabs.some((x) => x !== T && (x.status === "working" || x.status === "waiting-permission"))) return;
    parallelHintShown = true;
    showNotify({
      level: "info",
      message: "Another chat is working in this workspace, too — both can change the same files.",
      autoClose: 8000,
    });
  }

  // ── Prompts into a running Remote Control session (host: RemotePromptSender types them into the session) ──
  // The prompt stays in the input until the host reports it sent; the live mirror then shows it in the transcript.
  function sendRemotePrompt() {
    const text = composerText();
    const attachments = state.attachments.slice();
    T.remoteSend = "sending";
    post("prompt.send", { text, attachments: attachments.length ? attachments : undefined });
    updateSendEnabled();
  }
  function onRemotePrompt(m) {
    const s = m.state || "";
    if (s === "sending" || s === "queued") {
      T.remoteSend = s;
    } else {
      T.remoteSend = null;
      if (s === "sent" && !m.held) { // held: sent earlier as a normal prompt, the input is the next one already
        state.attachments = [];
        if (isActiveTab()) { input.value = ""; renderAttachments(); autoGrow(); }
        else if (T.composer) T.composer = null;
      } else if (s === "error" && m.message) {
        showNotify({ level: "warning", message: m.message, autoClose: 10000 });
      }
    }
    updateSendEnabled();
  }
  function updateRemoteSendFace() {
    const can = remoteCanPrompt();
    const pending = T.remoteSend;
    input.readOnly = !!pending;
    composer.classList.toggle("queued", !!pending);
    sendBtn.classList.remove("queue");
    sendBtn.classList.toggle("unqueue", pending === "queued");
    sendBtn.disabled = pending === "queued" ? false : !canSend();
    const slashLocked = !pending && remoteSlashLocked();
    const title = slashLocked ? REMOTE_SLASH_HINT : pending === "queued" ? "Take the waiting prompt back (Esc)"
      : can ? "Send to the remote session" : "Remote control is active";
    sendBtn.title = title;
    sendBtn.setAttribute("aria-label", title);
    queueHint.hidden = !pending && !slashLocked;
    queueHint.title = slashLocked ? REMOTE_SLASH_HINT : QUEUE_HINT_TITLE;
    queueHint.textContent = slashLocked ? "No slash commands during Remote Control" : pending === "queued"
      ? "Waiting · goes to the remote session when Claude is done there"
      : "Sending to the remote session…";
    if (can && !input.value && !T.promptSuggestion) input.placeholder = "Message the remote session…";
  }

  // Enter / the send button: send, or queue while a turn runs
  function submitComposer() {
    if (state.queued) return;
    if (isTurnActive()) queuePrompt();
    else sendPrompt();
  }

  sendBtn.addEventListener("click", () => {
    if (state.remoteActive && T.remoteSend === "queued") { post("remote.cancelPrompt", {}); return; }
    if (state.queued) { setQueued(false); input.focus(); return; }
    submitComposer();
  });

  // the working indicator's stop button
  function requestStop() {
    if (!isTurnActive()) return;
    T.stopRequested = true;
    post("turn.stop", {});
  }

  input.addEventListener("input", () => {
    autoGrow();
    updateSendEnabled();
    refreshSuggestionHint();
    maybeOpenSlashAutocomplete();
    maybeOpenAtAutocomplete();
  });

  input.addEventListener("keydown", (e) => {
    if (atAutoOpen && handleAtAutocompleteKey(e)) return;
    if (slashAutocompleteOpen && handleAutocompleteKey(e)) return;
    if (e.key === "Tab" && !e.shiftKey && !e.ctrlKey && !e.altKey && acceptPromptSuggestion()) {
      e.preventDefault();
      return;
    }
    if (e.key === "Escape" && state.queued) {
      setQueued(false); // take the queued prompt back — editable again
      return;
    }
    if (e.key === "Escape" && state.remoteActive && T.remoteSend === "queued") {
      post("remote.cancelPrompt", {}); // the waiting remote prompt comes back into the input
      return;
    }
    if (e.key === "Escape" && T.promptSuggestion && input.value === "") {
      setPromptSuggestion("");
      post("prompt.suggestionDismissed", {}); // the host forgets it too (else it returns after a restart)
      return;
    }
    if (e.key === "Enter" && !e.shiftKey) {
      e.preventDefault();
      submitComposer();
    }
  });

  // Escape closes any open overlay/popover. (There used to be a Ctrl+Esc "toggle composer
  // focus" shortcut, but Ctrl+Esc is reserved by Windows for the Start menu, so it was removed.)
  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      // a popover/modal above the plugins panel closes first; the next Esc closes the panel
      const hadOverlay = !!openOverlay || !!openModalEl;
      closeAllOverlays();
      if (!hadOverlay && loginUi) closeLoginDialog(true);
      else if (!hadOverlay) closeManagePanel();
    }
  });

  // Ctrl+V of a file/image copied in Windows: the textarea can't carry a path, so
  // let the host read the clipboard and return real paths as attachments. Plain
  // text still pastes natively — the paste event's file items are our only signal
  // that the clipboard actually holds a file/image.
  input.addEventListener("paste", (e) => {
    const dt = e.clipboardData;
    if (!dt) return;
    const hasFile =
      (dt.files && dt.files.length > 0) ||
      Array.prototype.some.call(dt.items || [], (it) => it.kind === "file");
    if (hasFile) {
      e.preventDefault();
      post("clipboard.paste", {});
    }
  });

  input.addEventListener("focus", () => {
    composer.classList.add("focused");
    refreshActiveFile();
  });

  // Returning focus to the chat (e.g. after changing the option in Tools → Options)
  // re-pulls the active-file state, so the chip reflects option + selection changes.
  window.addEventListener("focus", refreshActiveFile);

  function refreshActiveFile() {
    // host re-reads option + current editor selection and re-sends `activeFile`
    post("activeFile.refresh", {});
  }
  input.addEventListener("blur", () => composer.classList.remove("focused"));

  // -------------------------------------------------------------------------
  // Textarea auto-grow (max ~40% of panel height; ResizeObserver-driven)
  // -------------------------------------------------------------------------
  let maxInputHeight = 160;
  function recomputeMaxInputHeight() {
    const panelH = root.clientHeight || window.innerHeight;
    maxInputHeight = Math.max(40, Math.round(panelH * 0.4));
    input.style.maxHeight = maxInputHeight + "px";
    autoGrow();
  }
  // -------------------------------------------------------------------------
  // Prompt suggestion (host→web prompt.suggestion): the CLI's prediction of the next prompt, shown
  // as ghost text (an overlay over the empty input, with the Tab hint right after the text) while
  // the composer is empty. Tab takes it over into the input (edit it or send it with Enter), Escape
  // drops it. Never sent on its own — Tab only.
  // -------------------------------------------------------------------------
  function onPromptSuggestion(text) {
    // arrives a few seconds after the turn — ignore it if the next turn already started
    if (isTurnActive() || state.remoteActive) return;
    setPromptSuggestion(text);
  }
  function setPromptSuggestion(text) {
    T.promptSuggestion = (text || "").trim();
    if (!isActiveTab()) return;
    suggestionText.textContent = T.promptSuggestion;
    // the overlay replaces the placeholder while a suggestion exists (else both would show)
    input.placeholder = T.promptSuggestion ? "" : defaultPlaceholder;
    composer.classList.toggle("has-suggestion", !!T.promptSuggestion);
    refreshSuggestionHint();
  }
  function refreshSuggestionHint() {
    // ghost text + Tab hint only while the input is empty — typing hides them
    const show = !!(T.promptSuggestion && input.value === "");
    if (suggestionGhost.hidden === !show) return;
    suggestionGhost.hidden = !show;
    autoGrow(); // a long suggestion may wrap — make room for it (and shrink back once it's gone)
  }
  function acceptPromptSuggestion() {
    if (!T.promptSuggestion || input.value !== "") return false;
    const text = T.promptSuggestion;
    setPromptSuggestion(""); // consumed — clearing the input again shows the normal placeholder
    input.value = text;
    input.selectionStart = input.selectionEnd = text.length;
    autoGrow();
    updateSendEnabled();
    return true;
  }

  // host→web composer.append: append text (e.g. an editor selection added via the right-click
  // menu) to the composer, on its own line, then focus the composer with the caret at the end.
  function appendToComposer(text) {
    if (!text) return;
    unqueueForEdit();
    const cur = input.value;
    const sep = cur.length && !cur.endsWith("\n") ? "\n" : "";
    input.value = cur + sep + text;
    autoGrow();
    updateSendEnabled();
    input.focus();
    input.selectionStart = input.selectionEnd = input.value.length;
  }

  // host→web composer.focus (toolbar button / Alt+C): caret into the active tab's prompt
  // field, at the end of what is already typed. Leaves an open dialog/popover alone (it holds the focus).
  function focusComposer() {
    if (activeTab !== T || input.disabled) return;
    if (document.querySelector(".modal-backdrop, .popover")) return;
    input.focus();
    input.selectionStart = input.selectionEnd = input.value.length;
  }

  function autoGrow() {
    input.style.height = "auto";
    // the ghost overlay (empty input) needs as much height as its wrapped suggestion text
    const ghostH = suggestionGhost && !suggestionGhost.hidden ? suggestionGhost.scrollHeight : 0;
    const h = Math.min(Math.max(input.scrollHeight, ghostH), maxInputHeight);
    input.style.height = h + "px";
    input.style.overflowY = input.scrollHeight > maxInputHeight ? "auto" : "hidden";
  }

  // -------------------------------------------------------------------------
  // Attachments
  // -------------------------------------------------------------------------
  function addAttachment(name, path) {
    unqueueForEdit();
    state.attachments.push({
      id: "att-" + Date.now() + "-" + Math.random().toString(36).slice(2, 6),
      name,
      path: path || undefined,
    });
    renderAttachments();
  }
  function removeAttachment(id) {
    state.attachments = state.attachments.filter((a) => a.id !== id);
    renderAttachments();
  }
  function renderAttachments() {
    if (!isActiveTab()) return;
    attachmentsEl.innerHTML = "";
    updateSendEnabled(); // an attachment alone makes the prompt sendable (and removing the last one not)
    if (!state.attachments.length) { attachmentsEl.hidden = true; return; }
    attachmentsEl.hidden = false;
    state.attachments.forEach((a) => {
      const chip = el("div", "chip");
      if (a.path) chip.title = a.path;
      chip.appendChild(el("span", "chip-name", a.name));
      const openBtn = openFileButton(a.path);
      if (openBtn) chip.appendChild(openBtn);
      const x = el("button", "chip-x");
      x.type = "button";
      x.title = "Remove";
      x.setAttribute("aria-label", "Remove attachment");
      x.appendChild(svg('<path d="M6 6l12 12M18 6L6 18"/>', { width: 12, height: 12, "stroke-width": 2 }));
      x.addEventListener("click", () => removeAttachment(a.id));
      chip.appendChild(x);
      attachmentsEl.appendChild(chip);
    });
  }

  // -------------------------------------------------------------------------
  // Post-turn edit review (Auto-accept → "Review all edits at end of turn")
  // The host lists every file changed in the turn; each chip opens the file in the
  // in-editor per-hunk review. The next prompt is blocked until the list is empty
  // (every file reviewed, or "Keep all"). The host enforces the same gate.
  // -------------------------------------------------------------------------
  function applyTurnReviewList(files) {
    state.turnReview.files = Array.isArray(files) ? files.slice() : [];
    renderTurnReview();
    updateSendEnabled();
    updateTurnLocks();
  }
  function turnReviewFileDone(path) {
    state.turnReview.files = state.turnReview.files.filter((f) => f.path !== path);
    renderTurnReview();
    updateSendEnabled();
    updateTurnLocks();
  }
  // Per-file "all changes decided?" update from the editor review — enables/disables the chip's Finish button.
  function turnReviewFileState(path, allDecided) {
    const f = state.turnReview.files.find((x) => x.path === path);
    if (!f) return;
    f.allDecided = !!allDecided;
    renderTurnReview();
  }
  function clearTurnReview() {
    state.turnReview.files = [];
    renderTurnReview();
    updateSendEnabled();
    updateTurnLocks();
  }
  function renderTurnReview() {
    if (!isActiveTab()) return;
    turnReviewEl.innerHTML = "";
    const files = state.turnReview.files;
    if (!files.length) { turnReviewEl.hidden = true; return; }
    turnReviewEl.hidden = false;

    const head = el("div", "turn-review-head");
    const title = el("span", "turn-review-title",
      files.length + " changed file" + (files.length === 1 ? "" : "s") + " to review");
    title.title = "You can keep prompting — the changes of further turns are added to this list. "
      + "Each file is compared against how it was before Claude first touched it.";
    head.appendChild(title);
    const discard = el("button", "turn-review-discard", "Discard all");
    discard.title = "Revert every listed change (delete files Claude created since the review started)";
    discard.addEventListener("click", () => openConfirmModal({
      title: "Discard all changes",
      message: "Revert all " + files.length + " changed file" + (files.length === 1 ? "" : "s") +
        " to how they were before Claude first changed them? Files Claude created are deleted. This can't be undone.",
      confirmLabel: "Discard all",
      danger: true,
      onConfirm: () => post("editReview.discardAll", {}),
    }));
    head.appendChild(discard);
    const keep = el("button", "turn-review-keep", "Keep all");
    keep.title = "Accept every change as-is and continue";
    keep.addEventListener("click", () => post("editReview.keepAll", {}));
    head.appendChild(keep);
    turnReviewEl.appendChild(head);

    const list = el("div", "turn-review-files");
    files.forEach((f) => {
      const chip = el("div", "turn-review-chip");
      // clickable open area (icon + name + counts) — opens the file's in-editor review
      const open = el("button", "turn-review-open");
      open.appendChild(svg('<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><path d="M14 2v6h6"/>',
        { width: 13, height: 13, "stroke-width": 1.8 }));
      open.appendChild(el("span", "chip-name", f.name || f.path));
      // still-open added/removed line counts (the file leaves the list once finished)
      const added = f.added || 0, removed = f.removed || 0;
      if (added > 0) open.appendChild(el("span", "turn-review-add", "+" + added));
      if (removed > 0) open.appendChild(el("span", "turn-review-del", "−" + removed));
      open.title = "Open " + (f.path || f.name) + " for review";
      open.addEventListener("click", () => post("editReview.openTurnFile", { path: f.path }));
      chip.appendChild(open);
      // Finish — completes the file's review; enabled only once every change is decided
      const finish = el("button", "turn-review-finish", "Finish");
      finish.disabled = !f.allDecided;
      finish.title = f.allDecided
        ? "Complete the review for this file and remove it from the list"
        : "Decide every change in this file first (open it to review)";
      finish.addEventListener("click", () => {
        if (finish.disabled) return;
        post("editReview.finishTurnFile", { path: f.path });
      });
      chip.appendChild(finish);
      list.appendChild(chip);
    });
    turnReviewEl.appendChild(list);
  }

  // -------------------------------------------------------------------------
  // Overlays / popovers — anchored, clamped, close on outside-click & Esc
  // -------------------------------------------------------------------------
  let openOverlay = null; // { el, anchor, reposition }

  function closeAllOverlays() {
    closeModelFlyout(); // side-panel of the model picker (own element next to the popover)
    if (openOverlay) {
      openOverlay.el.remove();
      if (openOverlay.anchor) openOverlay.anchor.setAttribute("aria-expanded", "false");
      openOverlay = null;
    }
    closeSlashAutocomplete();
    closeAtAutocomplete();
    closeModal();
    closeImageLightbox();
  }

  // ───────── Model picker flyout ("More models") ─────────
  // A second, free-standing panel beside the Model·Mode popover instead of an inline expander:
  // the picker must not change size, and a child of .popover would be clipped by its
  // overflow-y:auto (its popIn animation leaves a transform behind, so even position:fixed would
  // be trapped). It therefore lives in #overlay-layer next to the popover and is torn down with it
  // (closeAllOverlays). Opens/closes on hover with a short grace period so the pointer can travel
  // across the gap, and on click for keyboard/touch users.
  let modelFlyout = null;
  let modelFlyoutCloseTimer = null;

  function closeModelFlyout() {
    if (modelFlyoutCloseTimer) { clearTimeout(modelFlyoutCloseTimer); modelFlyoutCloseTimer = null; }
    if (modelFlyout) { modelFlyout.remove(); modelFlyout = null; }
  }

  function scheduleModelFlyoutClose() {
    if (modelFlyoutCloseTimer) clearTimeout(modelFlyoutCloseTimer);
    modelFlyoutCloseTimer = setTimeout(closeModelFlyout, 220);
  }

  function openModelFlyout(popEl, toggleRow, models, buildRow) {
    if (modelFlyoutCloseTimer) { clearTimeout(modelFlyoutCloseTimer); modelFlyoutCloseTimer = null; }
    if (modelFlyout) return; // already open — hovering back in just cancels the pending close
    const fly = el("div", "popover mm-flyout");
    models.forEach((md) => fly.appendChild(buildRow(md)));
    fly.addEventListener("mouseenter", () => {
      if (modelFlyoutCloseTimer) { clearTimeout(modelFlyoutCloseTimer); modelFlyoutCloseTimer = null; }
    });
    fly.addEventListener("mouseleave", scheduleModelFlyoutClose);
    overlayLayer.appendChild(fly);
    modelFlyout = fly;

    // Left of the picker, top-aligned with its row; flips to the right when there is no room.
    const margin = 6;
    const pr = popEl.getBoundingClientRect();
    const tr = toggleRow.getBoundingClientRect();
    const fr = fly.getBoundingClientRect();
    let left = pr.left - fr.width - margin;
    if (left < margin) left = Math.min(pr.right + margin, window.innerWidth - fr.width - margin);
    let top = tr.top - 4;
    if (top + fr.height > window.innerHeight - margin) top = window.innerHeight - fr.height - margin;
    fly.style.left = Math.max(margin, left) + "px";
    fly.style.top = Math.max(margin, top) + "px";
  }

  function openPopover(anchor, contentEl, opts) {
    closeAllOverlays();
    opts = opts || {};
    overlayLayer.appendChild(contentEl);
    // optionally match another element's width (e.g. size the popover to the card)
    if (opts.matchWidthEl) contentEl.style.width = opts.matchWidthEl.getBoundingClientRect().width + "px";
    if (anchor) anchor.setAttribute("aria-expanded", "true");
    const reposition = () => positionPopover(anchor, contentEl, opts);
    reposition();
    openOverlay = { el: contentEl, anchor, reposition };
  }

  function positionPopover(anchor, popEl, opts) {
    const align = opts.align || "start";
    const side = opts.side || "bottom";
    const hAnchor = opts.hAnchorEl;
    const margin = 6;
    const ar = anchor.getBoundingClientRect();
    const vw = window.innerWidth, vh = window.innerHeight;
    // grow: let the popover use the available space in its preferred direction (up to the
    // window edge), so a tall menu fills the room above/below the anchor instead of being
    // pinned to the static CSS cap. Set BEFORE measuring so the height reflects the cap.
    if (opts.grow) {
      const spaceAbove = ar.top - margin * 2;
      const spaceBelow = vh - ar.bottom - margin * 2;
      const avail = side === "top"
        ? (spaceAbove >= 160 ? spaceAbove : spaceBelow)
        : (spaceBelow >= 160 ? spaceBelow : spaceAbove);
      popEl.style.maxHeight = Math.max(160, Math.min(avail, vh - margin * 2)) + "px";
    }
    const hr = (hAnchor || anchor).getBoundingClientRect(); // horizontal anchor (may differ, e.g. the card)
    const pr = popEl.getBoundingClientRect();
    let top, left;
    // vertical: prefer below, flip above if not enough room
    if (side === "top") {
      top = ar.top - pr.height - margin;
      if (top < margin) top = ar.bottom + margin;
    } else {
      top = ar.bottom + margin;
      if (top + pr.height > vh - margin) {
        const above = ar.top - pr.height - margin;
        if (above >= margin) top = above;
        else top = Math.max(margin, vh - pr.height - margin);
      }
    }
    // horizontal alignment (relative to the horizontal anchor)
    if (align === "end") left = hr.right - pr.width;
    else left = hr.left;
    // clamp/shift
    if (left + pr.width > vw - margin) left = vw - pr.width - margin;
    if (left < margin) left = margin;
    popEl.style.top = Math.max(margin, top) + "px";
    popEl.style.left = left + "px";
  }

  // outside click
  document.addEventListener("mousedown", (e) => {
    if (openOverlay && !openOverlay.el.contains(e.target) &&
        (!openOverlay.anchor || !openOverlay.anchor.contains(e.target)) &&
        // the model flyout is a sibling of the popover — a click in it is not "outside"
        (!modelFlyout || !modelFlyout.contains(e.target))) {
      closeAllOverlays();
    }
    if (slashAutocompleteOpen && slashAutoEl && !slashAutoEl.contains(e.target) && e.target !== input) {
      closeSlashAutocomplete();
    }
    if (atAutoOpen && atAutoEl && !atAutoEl.contains(e.target) && e.target !== input) {
      closeAtAutocomplete();
    }
  });

  // -------------------------------------------------------------------------
  // Selection context menu — right-click on a text selection → Copy.
  // (The WebView2 default context menu is disabled host-side, so we offer our own.)
  // -------------------------------------------------------------------------
  document.addEventListener("contextmenu", (e) => {
    const selected = (window.getSelection && window.getSelection().toString()) || "";
    if (!selected.trim()) return; // nothing selected → leave the (suppressed) default
    e.preventDefault();
    openContextMenu(e.clientX, e.clientY, [["Copy", () => copyText(selected)]]);
  });

  function openContextMenu(x, y, items) {
    closeAllOverlays();
    const pop = el("div", "popover context-menu");
    items.forEach(([label, fn]) => {
      const b = el("button", "menu-item", label);
      b.addEventListener("click", () => { closeAllOverlays(); fn(); });
      pop.appendChild(b);
    });
    overlayLayer.appendChild(pop);
    const margin = 6, r = pop.getBoundingClientRect();
    let left = x, top = y;
    if (left + r.width > window.innerWidth - margin) left = window.innerWidth - r.width - margin;
    if (top + r.height > window.innerHeight - margin) top = window.innerHeight - r.height - margin;
    pop.style.left = Math.max(margin, left) + "px";
    pop.style.top = Math.max(margin, top) + "px";
    openOverlay = { el: pop, anchor: null, reposition: function () {} };
  }

  // (copyText lives next to buildCodeBlock — a second declaration here used to shadow it.)

  // -------------------------------------------------------------------------
  // Image lightbox — click an image preview to view it large, with zoom + pan
  // -------------------------------------------------------------------------
  let lightboxEl = null;

  function closeImageLightbox() {
    if (lightboxEl) { lightboxEl.remove(); lightboxEl = null; }
  }

  /**
   * Opens `src` (a data: URI from attachment.preview) as a full-window overlay. Zoom: wheel at the
   * pointer, the −/+ buttons, +/-/0 keys, double-click toggles fit↔200%. Pan: drag once zoomed in.
   * Closed by Esc (global handler → closeAllOverlays), the ✕ button, or a click on the backdrop.
   */
  function openImageLightbox(src, name) {
    if (!src) return;
    closeAllOverlays();
    const MIN = 0.1, MAX = 8, STEP = 1.25;
    let scale = 1, tx = 0, ty = 0;

    const back = el("div", "lb-backdrop");
    back.setAttribute("role", "dialog");
    back.setAttribute("aria-label", name ? "Image: " + name : "Image");
    back.tabIndex = -1; // focusable so the +/-/0 keys reach it without stealing composer typing

    const bar = el("div", "lb-bar");
    bar.appendChild(el("span", "lb-name", name || ""));
    const zoomOut = el("button", "lb-btn", "−");
    zoomOut.title = "Zoom out (−)";
    const pct = el("span", "lb-zoom", "100%");
    const zoomIn = el("button", "lb-btn", "+");
    zoomIn.title = "Zoom in (+)";
    const resetBtn = el("button", "lb-btn lb-btn-text", "Reset");
    resetBtn.title = "Fit to window (0)";
    const closeBtn = el("button", "lb-btn lb-close", "✕");
    closeBtn.title = "Close (Esc)";
    [zoomOut, pct, zoomIn, resetBtn, closeBtn].forEach((n) => bar.appendChild(n));

    const stage = el("div", "lb-stage");
    const img = el("img", "lb-img");
    img.alt = name || "";
    img.src = src;
    stage.appendChild(img);
    back.appendChild(bar);
    back.appendChild(stage);

    function apply() {
      img.style.transform = "translate(" + tx + "px," + ty + "px) scale(" + scale + ")";
      pct.textContent = Math.round(scale * 100) + "%";
      stage.classList.toggle("zoomed", scale > 1.001);
    }
    /** Sets the zoom, keeping the point under (cx, cy) put when those are given (wheel zoom). */
    function setScale(next, cx, cy) {
      next = Math.min(MAX, Math.max(MIN, next));
      if (cx != null) {
        const r = stage.getBoundingClientRect();
        // offset of the cursor from the image's (translated) centre, in screen px
        const ox = cx - r.left - r.width / 2 - tx;
        const oy = cy - r.top - r.height / 2 - ty;
        const k = next / scale;
        tx -= ox * (k - 1);
        ty -= oy * (k - 1);
      }
      scale = next;
      apply();
    }
    function reset() { scale = 1; tx = 0; ty = 0; apply(); }

    zoomOut.addEventListener("click", () => setScale(scale / STEP));
    zoomIn.addEventListener("click", () => setScale(scale * STEP));
    resetBtn.addEventListener("click", reset);
    closeBtn.addEventListener("click", closeImageLightbox);
    stage.addEventListener("wheel", (e) => {
      e.preventDefault(); // no page scroll behind the overlay
      setScale(scale * (e.deltaY < 0 ? STEP : 1 / STEP), e.clientX, e.clientY);
    }, { passive: false });
    img.addEventListener("dblclick", (e) => {
      if (scale > 1.001) reset(); else setScale(2, e.clientX, e.clientY);
    });
    // click the empty stage (not the image) or the backdrop → close
    stage.addEventListener("mousedown", (e) => { if (e.target === stage) closeImageLightbox(); });

    // drag to pan — pointer events so a drag that leaves the window still ends cleanly
    let dragging = false, lastX = 0, lastY = 0;
    img.addEventListener("pointerdown", (e) => {
      if (e.button !== 0) return;
      dragging = true; lastX = e.clientX; lastY = e.clientY;
      try { img.setPointerCapture(e.pointerId); } catch (_) { /* older WebView2 */ }
      e.preventDefault();
    });
    img.addEventListener("pointermove", (e) => {
      if (!dragging) return;
      tx += e.clientX - lastX; ty += e.clientY - lastY;
      lastX = e.clientX; lastY = e.clientY;
      apply();
    });
    const endDrag = () => { dragging = false; };
    img.addEventListener("pointerup", endDrag);
    img.addEventListener("pointercancel", endDrag);

    back.addEventListener("keydown", (e) => {
      if (e.key === "+" || e.key === "=") { e.preventDefault(); setScale(scale * STEP); }
      else if (e.key === "-" || e.key === "_") { e.preventDefault(); setScale(scale / STEP); }
      else if (e.key === "0") { e.preventDefault(); reset(); }
    });

    overlayLayer.appendChild(back);
    lightboxEl = back;
    apply();
    back.focus();
  }

  // -------------------------------------------------------------------------
  // Rename modal (session.rename, §5.1)
  // -------------------------------------------------------------------------
  let openModalEl = null;

  function closeModal() {
    if (openModalEl) { openModalEl.remove(); openModalEl = null; }
  }

  function openRenameModal() {
    closeAllOverlays();
    const backdrop = el("div", "modal-backdrop");
    const modal = el("div", "modal");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", "Rename session");
    modal.appendChild(el("div", "modal-title", "Rename session"));

    const field = document.createElement("input");
    field.type = "text";
    field.className = "modal-input";
    field.value = state.title === "Untitled" ? "" : state.title;
    field.placeholder = "Session title";
    field.maxLength = 120;
    modal.appendChild(field);

    const actions = el("div", "modal-actions");
    const cancel = el("button", "modal-btn", "Cancel");
    const save = el("button", "modal-btn primary", "Save");
    cancel.addEventListener("click", closeModal);
    save.addEventListener("click", saveRename);
    actions.appendChild(cancel);
    actions.appendChild(save);
    modal.appendChild(actions);

    backdrop.appendChild(modal);
    backdrop.addEventListener("mousedown", (e) => { if (e.target === backdrop) closeModal(); });
    field.addEventListener("keydown", (e) => {
      if (e.key === "Enter") { e.preventDefault(); saveRename(); }
      else if (e.key === "Escape") { e.preventDefault(); closeModal(); }
    });

    function saveRename() {
      const title = field.value.trim();
      if (title && title !== state.title) {
        state.title = title; // optimistic — host persists and echoes via session.init/list
        updateTitle();
        post("session.rename", { sessionId: state.sessionId, title });
      }
      closeModal();
    }

    overlayLayer.appendChild(backdrop);
    openModalEl = backdrop;
    field.focus();
    field.select();
  }


  /** Generic confirmation modal (reused for destructive actions like deleting a session). */
  function openConfirmModal(opts) {
    closeAllOverlays();
    const backdrop = el("div", "modal-backdrop");
    const modal = el("div", "modal");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", opts.title);
    modal.appendChild(el("div", "modal-title", opts.title));
    modal.appendChild(el("div", "modal-body", opts.message));
    const actions = el("div", "modal-actions");
    const cancel = el("button", "modal-btn", "Cancel");
    const confirm = el("button", "modal-btn " + (opts.danger ? "danger" : "primary"), opts.confirmLabel || "OK");
    cancel.addEventListener("click", closeModal);
    confirm.addEventListener("click", () => { closeModal(); if (opts.onConfirm) opts.onConfirm(); });
    actions.appendChild(cancel);
    actions.appendChild(confirm);
    modal.appendChild(actions);
    backdrop.appendChild(modal);
    backdrop.addEventListener("mousedown", (e) => { if (e.target === backdrop) closeModal(); });
    modal.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); closeModal(); } });
    overlayLayer.appendChild(backdrop);
    openModalEl = backdrop;
    (opts.focusCancel ? cancel : confirm).focus(); // Enter activates the focused button
  }

  /** Trash button in the archive → confirm, then the host deletes the chat everywhere. */
  function confirmDeleteChat(s) {
    const back = chatsPanel.query;
    openConfirmModal({
      title: "Delete this chat for good?",
      message: "“" + (s.title || "Untitled") + "” and its checkpoints are deleted, and so is Claude Code's own copy: it cannot be continued with “claude --resume” in a terminal either.",
      confirmLabel: "Delete",
      danger: true,
      focusCancel: true,
      onConfirm: () => { post("archive.delete", { sessionId: s.id }); openChatsPanel("archive", back); },
    });
  }

  // -------------------------------------------------------------------------
  // Remote control — opens the CURRENT chat in an interactive `claude --remote-control`
  // session in the VS terminal (the CLI shows the QR/link there). Locks the composer +
  // transcript while active; "End remote session" closes the terminal and reloads the
  // (now-advanced) conversation. Host contract: remote.state { state, inTerminal, message }.
  // -------------------------------------------------------------------------

  /** Locks this chat's composer controls (+, /, Model·Mode, attachment chips); the other chats stay usable. */
  // canPrompt (background remote session): the composer, attachments and the active-file chip stay usable — prompts
  // go into the remote session. Slash commands / Model · Mode belong to the local session and stay locked either way.
  function setRemoteLocked(locked, canPrompt) {
    [$("btn-slash"), modelModeBtn].forEach((b) => { if (b) b.disabled = locked; });
    const composerLocked = locked && !canPrompt;
    [$("btn-plus"), activeFileChip].forEach((b) => { if (b) b.disabled = composerLocked; });
    input.disabled = composerLocked;
    root.classList.toggle("remote-locked", composerLocked);
  }

  function applyRemoteState(m) {
    const s = m.state || "";
    if (s === "pending") {
      // armed during a turn: a banner with Cancel, nothing locked, the turn's status stays
      T.remoteMsg = m;
      renderRemoteChrome();
      updateTurnLocks();
      renderTabStrip();
      return;
    }
    if (s === "stopped") {
      const wasPending = T.remoteMsg && T.remoteMsg.state === "pending";
      state.remoteActive = false;
      T.remoteMsg = null;
      renderRemoteChrome();
      if (wasPending) updateTurnLocks(); // cancelled before it started — the turn (if any) goes on
      else applyStatus("ready");
      renderTabStrip();
      return;
    }

    const wasActive = state.remoteActive;
    state.remoteActive = true;
    T.remoteMsg = m;
    setPromptSuggestion(""); // the remote session owns the conversation now
    if (!wasActive && isActiveTab()) closeAllOverlays(); // not on every status poll
    renderRemoteChrome();
    applyStatus("remote", m.activity === "busy" ? "Remote: Claude is working…" : "Remote control active");
    renderTabStrip();
  }

  /** The one link + QR code element shows the active tab's session; without a link the next one draws its own code. */
  function setRemoteLink(url) {
    remoteLink.hidden = !url;
    btnRemoteCopy.hidden = !url;
    if (!url) {
      remoteLink.removeAttribute("href");
      remoteQr.hidden = true;
    } else if (remoteLink.getAttribute("href") !== url) {
      remoteLink.href = url;
      remoteLink.textContent = url.replace(/^https:\/\//, "");
      drawQr(remoteQr, url);
    }
  }

  /** The Remote Control panel + composer lock of the active tab. Several tabs can run it; each shows its own. */
  function renderRemoteChrome() {
    if (!isActiveTab()) return;
    const m = T.remoteMsg;
    if (!m) T.remoteFolded = false; // the next session shows its code
    remotePanel.classList.toggle("min", !!T.remoteFolded);
    if (!m) {
      remotePanel.hidden = true;
      setRemoteLink("");
      setRemoteLocked(false);
      btnRemoteEnd.disabled = false;
      T.remoteSend = null;
      updateSendEnabled();
      return;
    }
    const s = m.state || "";
    if (s === "pending") {
      remotePanel.hidden = false;
      setRemoteLocked(false);
      setRemoteLink("");
      btnRemoteTerminal.hidden = true;
      remoteActivity.hidden = true;
      remoteStatus.classList.remove("error");
      remoteStatus.textContent = m.message || "Remote control starts as soon as Claude has finished this turn.";
      btnRemoteEnd.disabled = false;
      btnRemoteEnd.textContent = "Cancel";
      return;
    }
    remotePanel.hidden = false; // a banner above the transcript — the conversation below stays visible
    setRemoteLocked(true, !!m.canPrompt);
    btnRemoteEnd.disabled = false;
    remoteStatus.classList.toggle("error", s === "error");
    btnRemoteEnd.textContent = s === "error" ? "Close" : "End remote session";

    // link → QR code + copy (background session only; the console shows its own)
    setRemoteLink(m.url || "");
    btnRemoteTerminal.hidden = !m.canOpenTerminal;
    remoteActivity.hidden = !m.activity;
    remoteActivity.textContent = m.activity === "busy" ? "· working…" : m.activity === "idle" ? "· waiting" : "";
    remoteActivity.classList.toggle("busy", m.activity === "busy");

    if (s === "starting") {
      remoteStatus.textContent = m.inTerminal === false ? "Starting the remote session…"
        : "Starting remote control…";
    } else if (s === "error") {
      remoteStatus.textContent = m.message || "Remote control failed.";
    } else { // ready
      remoteStatus.textContent = (m.message
        || "Running in the terminal — scan the QR code or open the link shown there to connect from the Claude app or claude.ai/code.")
        + (m.canPrompt ? " You can also keep writing here — your prompts go into the remote session." : "");
    }
  }

  // QR code of the Remote Control link (qr.js: byte mode, ECC M) onto a canvas, with the quiet zone.
  function drawQr(canvas, text) {
    const ctx = canvas.getContext("2d");
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    let modules;
    try { modules = window.qrEncode(text); } catch (e) { modules = null; }
    if (!modules) { canvas.hidden = true; return; }
    canvas.hidden = false;
    const n = modules.length;
    const quiet = 2;
    const scale = Math.floor(canvas.width / (n + quiet * 2)) || 1;
    const offset = Math.floor((canvas.width - scale * n) / 2);
    ctx.fillStyle = "#fff";
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.fillStyle = "#000";
    for (let y = 0; y < n; y++)
      for (let x = 0; x < n; x++)
        if (modules[y][x]) ctx.fillRect(offset + x * scale, offset + y * scale, scale, scale);
  }

  btnRemoteCopy.addEventListener("click", () => {
    const url = remoteLink.href;
    if (!url) return;
    copyText(url);
    btnRemoteCopy.textContent = "Copied";
    setTimeout(() => { btnRemoteCopy.textContent = "Copy link"; }, 1500);
  });
  btnRemoteTerminal.addEventListener("click", () => post("remote.openTerminal", {}));
  // the head folds the code away (kept across status polls); its buttons don't fold
  function toggleRemoteFold() { activeTab.remoteFolded = remotePanel.classList.toggle("min"); }
  $("remote-head").addEventListener("click", toggleRemoteFold);
  remotePanel.querySelector(".remote-actions").addEventListener("click", (e) => e.stopPropagation());

  /** The broadcast icon of a tab: starts Remote Control there; while it is on, shows the tab / folds its panel. */
  function onTabRemoteClick(tab) {
    if (tab.remoteMsg && tab === activeTab) { toggleRemoteFold(); return; }
    selectTab(tab); // its panel shows the code
    if (tab.remoteMsg) return;
    post("remote.start", {});
    // optimistic — host confirms; while a turn runs it only arms the start (no lock, the turn goes on)
    applyRemoteState(isTurnActive()
      ? { state: "pending", message: "Remote control starts as soon as Claude has finished this turn." }
      : { state: "starting" });
  }

  btnRemoteEnd.addEventListener("click", () => {
    btnRemoteEnd.disabled = true;
    remoteStatus.classList.remove("error");
    remoteStatus.textContent = "Stopping…";
    post("remote.stop", {});
  });

  // -------------------------------------------------------------------------
  // "Plugins, skills & MCP" panel — a sheet over the chat (docs/plugins-skills-plan.md, phase 3: read-only).
  // Data comes from the host (manage.load → manage.plugins/available/skills/mcp/marketplaces); every tab is
  // loaded on first view and on ↻. Esc / ✕ closes it.
  // -------------------------------------------------------------------------
  const MANAGE_TABS = [
    ["installed", "Installed"],
    ["discover", "Discover"],
    ["skills", "Skills"],
    ["mcp", "MCP servers"],
    ["marketplaces", "Marketplaces"],
  ];
  const DISCOVER_PAGE = 60;
  let manageEl = null;
  const manage = {
    tab: "installed",
    data: {},        // tab → payload of its manage.* answer
    loading: {},     // tab → true while a load runs
    errors: {},      // tab → message
    details: {},     // plugin id → details | "loading" | null (none)
    staleDetails: false, // read them again with the next plugin list
    expanded: new Set(),
    search: "",
    market: "",
    limit: DISCOVER_PAGE,
  };

  function openManagePanel(tab) {
    closeAllOverlays();
    closeManagePanel();
    manage.tab = tab || manage.tab;
    manage.data = {}; manage.errors = {}; manage.details = {}; manage.expanded = new Set();
    manage.limit = DISCOVER_PAGE;
    const sheet = el("div", "manage-sheet");
    sheet.setAttribute("role", "dialog");
    sheet.setAttribute("aria-label", "Plugins, skills & MCP");
    overlayLayer.appendChild(sheet);
    manageEl = sheet;
    renderManage();
    loadManageTab(manage.tab);
  }

  function closeManagePanel() {
    if (manageEl) { manageEl.remove(); manageEl = null; }
  }

  function loadManageTab(tab, force) {
    if (!force && (manage.data[tab] || manage.loading[tab])) return;
    manage.loading[tab] = true;
    delete manage.errors[tab];
    post("manage.load", { tab });
    renderManage();
  }

  // ── actions (phase 4): one request per click, the row shows "busy" until manage.actionResult ──
  let manageReq = 0;
  const manageBusy = {};    // row key → true while its action runs
  const manageSettling = {}; // tab → row keys that are busy until its list has been read again
  const managePending = {}; // requestId → { action, payload, key, label }

  function manageAction(action, payload, key, label) {
    const requestId = "m" + (++manageReq);
    managePending[requestId] = { action, payload, key, label };
    if (key) manageBusy[key] = true;
    post("manage.action", Object.assign({ requestId, action }, payload));
    renderManage();
  }

  function onManageActionResult(m) {
    const p = managePending[m.requestId] || {};
    delete managePending[m.requestId];
    // The row stays "Working…" until the list with the new state is there — it would show the old one in between.
    if (p.key && m.ok && manageEl && (m.reload || []).indexOf(manage.tab) >= 0)
      (manageSettling[manage.tab] = manageSettling[manage.tab] || []).push(p.key);
    else if (p.key) delete manageBusy[p.key];
    if (m.confirm && m.confirm.sha256) {
      // the marketplace wants to run a command for this plugin — a person has to see it first
      openConfirmModal({
        title: "Run this command?",
        message: "The marketplace runs this command to " + (p.action === "plugin.update" ? "update" : "install")
          + " the plugin. It runs on this computer with your rights:\n\n" + (m.confirm.command || "(the CLI did not show the command)")
          + "\n\nOnly continue if you trust this marketplace.",
        confirmLabel: "Run and continue",
        danger: true,
        focusCancel: true, // it opens on its own, seconds after the click: an Enter meant for something else must not run it
        onConfirm: () => manageAction(p.action, Object.assign({}, p.payload, { acceptSha256: m.confirm.sha256 }), p.key, p.label),
      });
    } else if (!m.ok) {
      showNotify({ level: "error", message: (p.label ? p.label + ": " : "") + (m.message || "The Claude CLI reported an error.") });
    } else if (m.message && p.action !== "skill.state" && p.action !== "skill.bundled") {
      // the CLI prints progress too ("Cloning…", a headers block) — the line that says what happened is enough
      const lines = String(m.message).split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
      const line = lines.find((l) => /^(Successfully|Added|Removed|Updated|Created|Deleted)\b/.test(l)) || lines[lines.length - 1];
      showNotify({ level: "info", message: line, autoClose: 5000 });
    }
    if (m.openPath) post("editor.openFile", { path: m.openPath });
    (m.reload || []).forEach((tab) => {
      if (tab === "installed") manage.staleDetails = true;
      if (manageEl && manage.tab === tab) loadManageTab(tab, true); // the old list stays on screen meanwhile
      else delete manage.data[tab];
    });
    if (manageEl) renderManage();
  }

  /** A small form in a modal: fields = [{ key, label, type: text|textarea|select|password, options, value,
      placeholder, hint }]. onSubmit(values) returns an error text (shown, the modal stays) or nothing. */
  function openFormModal(opts) {
    closeAllOverlays();
    const backdrop = el("div", "modal-backdrop");
    const modal = el("div", "modal manage-form");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", opts.title);
    modal.appendChild(el("div", "modal-title", opts.title));
    if (opts.intro) modal.appendChild(el("div", "modal-body", opts.intro));
    const inputs = {};
    const shown = {};
    (opts.fields || []).forEach((f) => {
      const wrap = el("label", "manage-field");
      wrap.appendChild(el("span", "manage-field-label", f.label));
      let input;
      if (f.type === "select") {
        input = document.createElement("select");
        f.options.forEach(([v, l]) => {
          const o = document.createElement("option");
          o.value = v; o.textContent = l;
          if (v === f.value) o.selected = true;
          input.appendChild(o);
        });
      } else if (f.type === "textarea") {
        input = document.createElement("textarea");
        input.rows = f.rows || 3;
      } else {
        input = document.createElement("input");
        input.type = f.type === "password" ? "password" : "text";
      }
      input.className = "modal-input";
      if (f.type !== "select") input.value = f.value || "";
      if (f.placeholder) input.placeholder = f.placeholder;
      input.spellcheck = false;
      wrap.appendChild(input);
      if (f.hint) wrap.appendChild(el("span", "manage-field-hint", f.hint));
      inputs[f.key] = input;
      shown[f.key] = wrap;
      modal.appendChild(wrap);
    });
    const error = el("div", "manage-form-error");
    error.hidden = true;
    if (opts.warning) modal.appendChild(el("div", "manage-warning", opts.warning));
    modal.appendChild(error);
    const actions = el("div", "modal-actions");
    const cancel = el("button", "modal-btn", "Cancel");
    const ok = el("button", "modal-btn primary", opts.confirmLabel || "OK");
    const values = () => Object.fromEntries(Object.keys(inputs).map((k) => [k, inputs[k].value]));
    const submit = () => {
      const err = opts.onSubmit ? opts.onSubmit(values()) : null;
      if (err) { error.textContent = err; error.hidden = false; return; }
      closeModal();
    };
    cancel.addEventListener("click", closeModal);
    ok.addEventListener("click", submit);
    actions.appendChild(cancel);
    actions.appendChild(ok);
    modal.appendChild(actions);
    backdrop.appendChild(modal);
    backdrop.addEventListener("mousedown", (e) => { if (e.target === backdrop) closeModal(); });
    modal.addEventListener("keydown", (e) => {
      if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); closeModal(); }
      if (e.key === "Enter" && e.target.tagName === "INPUT") { e.preventDefault(); submit(); }
    });
    // fields that only apply to some choices (e.g. command vs. URL)
    const refresh = () => (opts.fields || []).forEach((f) => { if (f.showIf) shown[f.key].hidden = !f.showIf(values()); });
    Object.values(inputs).forEach((i) => i.addEventListener("change", refresh));
    refresh();
    overlayLayer.appendChild(backdrop);
    openModalEl = backdrop;
    const first = modal.querySelector("input, textarea, select");
    if (first) first.focus();
  }

  /** "a b 'c d' \"e f\"" → ["a", "b", "c d", "e f"] — how the user writes a command line. */
  function splitArgs(text) {
    const out = [];
    const re = /"([^"]*)"|'([^']*)'|(\S+)/g;
    let m;
    while ((m = re.exec(text || ""))) out.push(m[1] != null ? m[1] : m[2] != null ? m[2] : m[3]);
    return out;
  }

  /** "KEY=value" lines (env) or "Name: value" lines (headers) → object; null + the bad line on an error. */
  function parsePairs(text, sep) {
    const result = {};
    for (const raw of (text || "").split(/\r?\n/)) {
      const line = raw.trim();
      if (!line) continue;
      const i = line.indexOf(sep);
      if (i <= 0) return { error: line };
      result[line.slice(0, i).trim()] = line.slice(i + sep.length).trim();
    }
    return { result };
  }

  const SCOPE_CHOICES = [
    ["user", "All my projects (user)"],
    ["project", "This project, shared with the team (project)"],
    ["local", "This project, only on this computer (local)"],
  ];
  const PROJECT_SCOPE_WARNING = "\"project\" writes into the workspace's .claude/settings.json, which is usually committed — everyone who works on the repository gets it.";

  function onManageMessage(m) {
    const tabOf = { "manage.plugins": "installed", "manage.available": "discover", "manage.skills": "skills",
      "manage.mcp": "mcp", "manage.marketplaces": "marketplaces" };
    if (m.type === "manage.actionResult") return onManageActionResult(m);
    if (m.type === "manage.details") {
      manage.details[m.id] = m.details || null;
    } else if (m.type === "manage.error") {
      manage.loading[m.tab] = false;
      manage.errors[m.tab] = m.message || "Something went wrong.";
      settleManageRows(m.tab);
    } else if (tabOf[m.type]) {
      manage.loading[tabOf[m.type]] = false;
      manage.data[tabOf[m.type]] = m;
      settleManageRows(tabOf[m.type]);
      if (m.type === "manage.plugins" && manage.staleDetails) reloadPluginDetails(m.installed || []);
    }
    if (manageEl) renderManage();
  }

  function settleManageRows(tab) {
    (manageSettling[tab] || []).forEach((key) => { delete manageBusy[key]; });
    delete manageSettling[tab];
  }

  /** After a change or ↻ the details are read again: right away for the open rows, for the others when they open. */
  function reloadPluginDetails(plugins) {
    manage.staleDetails = false;
    const old = manage.details;
    manage.details = {};
    plugins.forEach((p) => {
      if (!manage.expanded.has(p.id)) return;
      manage.details[p.id] = old[p.id] || "loading"; // keep showing the old ones until the new ones are there
      post("manage.details", { id: p.id });
    });
  }

  function renderManage() {
    if (!manageEl) return;
    const keepScroll = manageEl.querySelector(".manage-body");
    const scrollTop = keepScroll ? keepScroll.scrollTop : 0;
    const searchFocused = document.activeElement && document.activeElement.classList.contains("manage-search");
    manageEl.innerHTML = "";

    const head = el("div", "manage-head");
    head.appendChild(el("div", "manage-title", "Plugins, skills & MCP"));
    const reload = el("button", "icon-btn small manage-reload");
    reload.title = "Reload this list";
    reload.setAttribute("aria-label", "Reload");
    reload.appendChild(svg('<path d="M20 11a8 8 0 1 0-2.3 5.7"/><path d="M20 4v7h-7"/>', { width: 15, height: 15 }));
    reload.addEventListener("click", () => {
      if (manage.tab === "installed") manage.staleDetails = true;
      loadManageTab(manage.tab, true);
    });
    reload.classList.toggle("busy", !!manage.loading[manage.tab]);
    head.appendChild(reload);
    const close = el("button", "icon-btn small");
    close.title = "Close (Esc)";
    close.setAttribute("aria-label", "Close");
    close.appendChild(svg('<path d="M6 6l12 12M18 6L6 18"/>', { width: 15, height: 15, "stroke-width": 2 }));
    close.addEventListener("click", closeManagePanel);
    head.appendChild(close);
    manageEl.appendChild(head);

    const tabs = el("div", "manage-tabs");
    tabs.setAttribute("role", "tablist");
    MANAGE_TABS.forEach(([id, label]) => {
      const b = el("button", "manage-tab" + (manage.tab === id ? " active" : ""), label);
      b.setAttribute("role", "tab");
      b.setAttribute("aria-selected", manage.tab === id ? "true" : "false");
      b.addEventListener("click", () => {
        manage.tab = id;
        renderManage();
        loadManageTab(id);
      });
      tabs.appendChild(b);
    });
    manageEl.appendChild(tabs);

    const body = el("div", "manage-body");
    const tab = manage.tab;
    if (manage.errors[tab]) {
      body.appendChild(el("div", "manage-error", manage.errors[tab]));
    } else if (!manage.data[tab]) {
      body.appendChild(el("div", "manage-empty",
        tab === "mcp" ? "Checking MCP servers… (each one is started briefly)"
          : tab === "discover" ? "Loading the marketplace catalog…" : "Loading…"));
    } else {
      ({ installed: renderManageInstalled, discover: renderManageDiscover, skills: renderManageSkills,
         mcp: renderManageMcp, marketplaces: renderManageMarketplaces })[tab](body, manage.data[tab]);
    }
    manageEl.appendChild(body);
    manageEl.appendChild(el("div", "manage-foot",
      "Changes apply from the next prompt. Everything here runs through the official Claude CLI."));
    body.scrollTop = scrollTop;
    if (searchFocused) {
      const s = manageEl.querySelector(".manage-search");
      if (s) { s.focus(); s.selectionStart = s.selectionEnd = s.value.length; }
    }
  }

  function manageBadge(text, kind, title) {
    const b = el("span", "manage-badge" + (kind ? " " + kind : ""), text);
    if (title) b.title = title;
    return b;
  }

  const SCOPE_HINTS = {
    user: "Your settings — every project",
    project: "This project's .claude/settings.json — usually committed and shared with the team",
    local: "This project, only on this machine (.claude/settings.local.json)",
    managed: "Set by your organization",
    synced: "Synced from claude.ai — managed there",
  };

  function renderManageInstalled(body, data) {
    const list = data.installed || [];
    if (!list.length) { body.appendChild(el("div", "manage-empty", "No plugins installed. Find some under Discover.")); return; }
    list.forEach((p) => {
      const row = el("div", "manage-row" + (p.enabled ? "" : " off"));
      const top = el("div", "manage-row-top manage-clickable");
      const chev = el("span", "manage-chev" + (manage.expanded.has(p.id) ? " open" : ""), "›");
      top.appendChild(chev);
      top.appendChild(el("span", "manage-name", p.name));
      if (p.version) top.appendChild(manageBadge(String(p.version).length > 12 ? String(p.version).slice(0, 7) : p.version, "muted", p.version));
      top.appendChild(el("span", "manage-sub", p.marketplace));
      const right = el("span", "manage-right");
      right.appendChild(manageBadge(p.scope, "scope", SCOPE_HINTS[p.scope] || ""));
      const key = "plugin:" + p.id;
      if (manageBusy[key]) right.appendChild(manageBadge("Working…", "muted"));
      else if (pluginManaged(p)) right.appendChild(manageBadge(p.enabled ? "On" : "Off", p.enabled ? "on" : "offb", SCOPE_HINTS[p.scope]));
      else right.appendChild(manageSwitch(p.enabled, (p.enabled ? "Switch off" : "Switch on") + " (" + p.scope + " settings)", () =>
        manageAction(p.enabled ? "plugin.disable" : "plugin.enable", { id: p.id, scope: p.scope }, key, p.name)));
      top.appendChild(right);
      top.addEventListener("click", () => {
        if (manage.expanded.has(p.id)) manage.expanded.delete(p.id);
        else {
          manage.expanded.add(p.id);
          if (!(p.id in manage.details)) { manage.details[p.id] = "loading"; post("manage.details", { id: p.id }); }
        }
        renderManage();
      });
      row.appendChild(top);
      (p.errors || []).forEach((e) => row.appendChild(el("div", "manage-row-error", e)));
      if (manage.expanded.has(p.id)) row.appendChild(buildPluginDetails(p, manage.details[p.id]));
      body.appendChild(row);
    });
  }

  function buildPluginDetails(p, d) {
    const box = el("div", "manage-details");
    if (d === "loading") { box.appendChild(el("div", "manage-dim", "Loading details…")); return box; }
    if (!d) { // e.g. a broken plugin — that is the one to update or remove
      box.appendChild(el("div", "manage-dim", "No details available."));
      if (!pluginManaged(p)) box.appendChild(pluginActions(p));
      return box;
    }
    if (d.description) box.appendChild(el("div", "manage-desc", d.description));
    if (d.alwaysOnTokens != null) {
      const cost = el("div", "manage-cost");
      cost.appendChild(el("span", "manage-cost-num", "~" + formatTokensShort(d.alwaysOnTokens)));
      cost.appendChild(el("span", "manage-dim", " tokens added to every session"));
      box.appendChild(cost);
    }
    const inv = d.inventory || {};
    Object.keys(inv).forEach((kind) => {
      const names = inv[kind] || [];
      if (!names.length) return;
      const line = el("div", "manage-inv");
      line.appendChild(el("span", "manage-inv-kind", kind + " (" + names.length + ")"));
      line.appendChild(el("span", "manage-inv-items", names.join(", ")));
      box.appendChild(line);
    });
    const meta = [];
    if (p.installedAt) meta.push("installed " + relativeTime(p.installedAt));
    if (p.lastUpdated && p.lastUpdated !== p.installedAt) meta.push("updated " + relativeTime(p.lastUpdated));
    if (p.projectPath) meta.push(p.projectPath);
    if (meta.length) box.appendChild(el("div", "manage-dim", meta.join(" · ")));
    if (!Object.keys(inv).length && d.raw) box.appendChild(el("pre", "manage-raw", d.raw)); // parsing found nothing — show the CLI's text
    if (!pluginManaged(p)) box.appendChild(pluginActions(p));
    return box;
  }

  /** Synced (claude.ai) and managed (organization) plugins are shown, not changed here. */
  function pluginManaged(p) {
    return p.scope === "synced" || p.scope === "managed";
  }

  function pluginActions(p) {
    const bar = el("div", "manage-actions");
    const key = "plugin:" + p.id;
    const update = el("button", "modal-btn", "Update");
    update.disabled = !!manageBusy[key];
    update.addEventListener("click", (e) => {
      e.stopPropagation();
      manageAction("plugin.update", { id: p.id, scope: p.scope }, key, p.name);
    });
    const remove = el("button", "modal-btn danger", "Remove…");
    remove.disabled = !!manageBusy[key];
    remove.addEventListener("click", (e) => {
      e.stopPropagation();
      openFormModal({
        title: "Remove " + p.name,
        intro: "Uninstalls the plugin from the " + p.scope + " settings. Its skills, hooks and MCP servers are gone from the next prompt on.",
        fields: [{ key: "data", label: "Saved data of the plugin", type: "select", value: "delete",
          options: [["delete", "Delete it"], ["keep", "Keep it (for a reinstall)"]] }],
        confirmLabel: "Remove",
        onSubmit: (v) => { manageAction("plugin.uninstall", { id: p.id, scope: p.scope, keepData: v.data === "keep" }, key, p.name); },
      });
    });
    bar.appendChild(update);
    bar.appendChild(remove);
    return bar;
  }

  /** An on/off switch; the click runs `onToggle`. */
  function manageSwitch(on, title, onToggle) {
    const b = el("button", "manage-switch" + (on ? " on" : ""));
    b.setAttribute("role", "switch");
    b.setAttribute("aria-checked", on ? "true" : "false");
    b.title = title;
    b.appendChild(el("span", "manage-switch-knob"));
    b.addEventListener("click", (e) => { e.stopPropagation(); onToggle(); });
    return b;
  }

  function renderManageDiscover(body, data) {
    const all = data.plugins || [];
    const installed = new Set(data.installedIds || []);
    const bar = el("div", "manage-filter");
    const search = document.createElement("input");
    search.type = "search";
    search.className = "manage-search";
    search.placeholder = "Search " + all.length.toLocaleString() + " plugins…";
    search.value = manage.search;
    search.addEventListener("input", () => { manage.search = search.value; manage.limit = DISCOVER_PAGE; renderManage(); });
    bar.appendChild(search);
    const markets = Array.from(new Set(all.map((p) => p.marketplace).filter(Boolean))).sort();
    const sel = document.createElement("select");
    sel.className = "manage-select";
    [["", "All marketplaces"]].concat(markets.map((m) => [m, m])).forEach(([v, l]) => {
      const o = document.createElement("option");
      o.value = v; o.textContent = l;
      if (v === manage.market) o.selected = true;
      sel.appendChild(o);
    });
    sel.addEventListener("change", () => { manage.market = sel.value; manage.limit = DISCOVER_PAGE; renderManage(); });
    bar.appendChild(sel);
    body.appendChild(bar);

    const q = manage.search.trim().toLowerCase();
    const hits = all
      .filter((p) => !manage.market || p.marketplace === manage.market)
      .filter((p) => !q || (p.name || "").toLowerCase().includes(q) || (p.description || "").toLowerCase().includes(q))
      .sort((a, b) => (b.installCount || 0) - (a.installCount || 0));
    if (!hits.length) { body.appendChild(el("div", "manage-empty", "Nothing matches.")); return; }
    hits.slice(0, manage.limit).forEach((p) => {
      const row = el("div", "manage-row");
      const top = el("div", "manage-row-top");
      top.appendChild(el("span", "manage-name", p.name));
      top.appendChild(el("span", "manage-sub", p.marketplace));
      const right = el("span", "manage-right");
      if (p.installCount) right.appendChild(manageBadge(formatCount(p.installCount) + " installs", "muted"));
      const key = "install:" + p.id;
      if (installed.has(p.id)) right.appendChild(manageBadge("Installed", "on"));
      else if (manageBusy[key]) right.appendChild(manageBadge("Installing…", "muted"));
      else {
        const inst = el("button", "modal-btn manage-small", "Install…");
        inst.addEventListener("click", () => openInstallDialog(p, key));
        right.appendChild(inst);
      }
      top.appendChild(right);
      row.appendChild(top);
      if (p.description) row.appendChild(el("div", "manage-desc clamp", p.description));
      body.appendChild(row);
    });
    if (hits.length > manage.limit) {
      const more = el("button", "modal-btn manage-more", "Show more (" + (hits.length - manage.limit).toLocaleString() + " left)");
      more.addEventListener("click", () => { manage.limit += DISCOVER_PAGE; renderManage(); });
      body.appendChild(more);
    }
  }

  function openInstallDialog(p, key) {
    openFormModal({
      title: "Install " + p.name,
      intro: p.description || "",
      fields: [{ key: "scope", label: "Switch it on for", type: "select", value: "user", options: SCOPE_CHOICES,
        hint: "Project and local need an open solution or folder." }],
      warning: "Plugins run code on this computer — hooks, MCP servers and scripts, with your rights. Only install plugins you trust. "
        + PROJECT_SCOPE_WARNING,
      confirmLabel: "Install",
      onSubmit: (v) => { manageAction("plugin.install", { id: p.id, scope: v.scope }, key, p.name); },
    });
  }

  function formatCount(n) {
    if (n >= 1000000) return (Math.round(n / 100000) / 10) + "M";
    if (n >= 1000) return Math.round(n / 1000) + "k";
    return String(n);
  }

  const SKILL_GROUPS = [
    ["personal", "Your skills", "~/.claude/skills"],
    ["project", "This project", ".claude/skills in the workspace or a parent folder"],
    ["plugin", "From plugins", "Switched on and off with their plugin"],
    ["synced", "Synced from claude.ai", "~/.claude/skills/synced"],
    ["bundled", "Built into Claude Code", ""],
  ];
  const SKILL_STATES = {
    "on": ["On", "on", "Claude sees the name and description and may use it; it's in the / menu"],
    "name-only": ["Name only", "muted", "Claude sees only the name; it's in the / menu"],
    "user-invocable-only": ["Only via /", "muted", "Hidden from Claude — you can still run it from the / menu"],
    "off": ["Off", "offb", "Hidden from Claude and from the / menu"],
  };

  function renderManageSkills(body, data) {
    const skills = data.skills || [];
    // where visibility changes are saved: like the CLI's own /skills menu, this project only on this
    // computer by default; "user" = every project
    if (!data.hasWorkspace) manage.skillScope = "user";
    const scope = manage.skillScope || "local";
    const bar = el("div", "manage-filter");
    const scopeSel = document.createElement("select");
    scopeSel.className = "manage-select";
    scopeSel.title = "Where on/off changes of a skill are saved";
    [["local", "Save for this project, on this computer"], ["user", "Save for all my projects"]]
      .filter(([v]) => data.hasWorkspace || v === "user")
      .forEach(([v, l]) => {
        const o = document.createElement("option");
        o.value = v; o.textContent = l;
        if (v === scope) o.selected = true;
        scopeSel.appendChild(o);
      });
    scopeSel.addEventListener("change", () => { manage.skillScope = scopeSel.value; });
    bar.appendChild(scopeSel);
    const create = el("button", "modal-btn manage-small", "New skill…");
    create.addEventListener("click", () => openNewSkillDialog(data.hasWorkspace));
    bar.appendChild(create);
    body.appendChild(bar);

    const bundled = el("div", "manage-row-top manage-note");
    bundled.appendChild(el("span", null, "Skills built into Claude Code"
      + (data.bundledScope ? " (" + data.bundledScope + " settings)" : "")));
    const bRight = el("span", "manage-right");
    if (manageBusy["skills:bundled"]) bRight.appendChild(manageBadge("Saving…", "muted"));
    else bRight.appendChild(manageSwitch(!data.bundledDisabled,
      data.bundledDisabled ? "Switch the built-in skills back on" : "Switch off every built-in skill at once",
      () => manageAction("skill.bundled", { disabled: !data.bundledDisabled, scope }, "skills:bundled", "Built-in skills")));
    bundled.appendChild(bRight);
    body.appendChild(bundled);
    if (!data.loadedKnown)
      body.appendChild(el("div", "manage-note", "Send a prompt in this window to see which skills the session actually loaded."));
    SKILL_GROUPS.forEach(([source, title, hint]) => {
      const group = skills.filter((s) => s.source === source);
      if (!group.length) return;
      const h = el("div", "manage-group", title);
      if (hint) h.title = hint;
      body.appendChild(h);
      group.forEach((s) => {
        const row = el("div", "manage-row" + (s.state === "off" ? " off" : ""));
        const top = el("div", "manage-row-top");
        top.appendChild(el("span", "manage-name", s.name));
        const right = el("span", "manage-right");
        if (s.loaded === false && data.loadedKnown) right.appendChild(manageBadge("not loaded", "muted",
          "The last session did not load it (a new skill loads with the next prompt; nested ones when Claude works in their folder)"));
        const key = "skill:" + s.name;
        if (manageBusy[key]) right.appendChild(manageBadge("Saving…", "muted"));
        else if (s.canOverride) right.appendChild(skillStateSelect(s, scope, key));
        if (s.file) {
          const open = el("button", "icon-btn small manage-open");
          open.title = "Open SKILL.md in the editor";
          open.setAttribute("aria-label", "Open SKILL.md");
          open.appendChild(svg('<path d="M14 3h7v7"/><path d="M10 14L21 3"/><path d="M21 14v5a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5"/>', { width: 13, height: 13 }));
          open.addEventListener("click", () => post("editor.openFile", { path: s.file }));
          right.appendChild(open);
        }
        if (s.canEdit && s.file) {
          const del = el("button", "icon-btn small manage-open");
          del.title = "Delete this skill";
          del.setAttribute("aria-label", "Delete skill");
          del.appendChild(iconTrash());
          del.addEventListener("click", () => openConfirmModal({
            title: "Delete skill",
            message: "Delete “" + s.name + "”? Its folder is removed:\n" + s.file.replace(/[\\/]SKILL\.md$/i, ""),
            confirmLabel: "Delete",
            danger: true,
            onConfirm: () => manageAction("skill.delete", { file: s.file }, key, s.name),
          }));
          right.appendChild(del);
        }
        top.appendChild(right);
        row.appendChild(top);
        if (s.description) row.appendChild(el("div", "manage-desc clamp", s.description));
        body.appendChild(row);
      });
    });
    if (!skills.length) body.appendChild(el("div", "manage-empty", "No skills found."));
  }

  function skillStateSelect(s, scope, key) {
    const sel = document.createElement("select");
    sel.className = "manage-select manage-state";
    Object.keys(SKILL_STATES).forEach((v) => {
      const o = document.createElement("option");
      o.value = v; o.textContent = SKILL_STATES[v][0];
      o.title = SKILL_STATES[v][2];
      if (v === s.state) o.selected = true;
      sel.appendChild(o);
    });
    sel.title = (SKILL_STATES[s.state] || SKILL_STATES.on)[2] + (s.stateScope ? " — set in " + s.stateScope + " settings" : "");
    sel.addEventListener("change", () => manageAction("skill.state", { name: s.name, value: sel.value, scope }, key, s.name));
    return sel;
  }

  function openNewSkillDialog(hasWorkspace) {
    openFormModal({
      title: "New skill",
      intro: "Creates a folder with a SKILL.md and opens it in the editor. Claude can use it from the next prompt.",
      fields: [
        { key: "name", label: "Name", placeholder: "release-notes", hint: "Lowercase letters, digits and hyphens." },
        { key: "description", label: "When should Claude use it?", type: "textarea", rows: 2,
          placeholder: "Writes release notes from the changelog and merged pull requests." },
        { key: "where", label: "For", type: "select", value: "personal",
          options: [["personal", "Me, in every project (~/.claude/skills)"]].concat(hasWorkspace
            ? [["project", "This project, shared via the repository (.claude/skills)"]] : []) },
      ],
      confirmLabel: "Create",
      onSubmit: (v) => {
        const name = (v.name || "").trim();
        if (!/^[a-z0-9][a-z0-9-]{0,63}$/.test(name)) return "Use lowercase letters, digits and hyphens (at most 64), starting with a letter or digit.";
        manageAction("skill.create", { name, description: (v.description || "").trim(), where: v.where }, "skills:new", name);
      },
    });
  }

  const MCP_STATUS = {
    connected: ["Connected", "ok"],
    failed: ["Failed", "bad"],
    pending: ["Waiting for approval", "warn"],
    "needs-auth": ["Needs sign-in", "warn"],
    unknown: ["Not checked", "idle"],
  };

  function renderManageMcp(body, data) {
    const servers = data.servers || [];
    const bar = el("div", "manage-filter");
    bar.appendChild(el("span", "manage-dim manage-grow",
      "Prompts from " + hostName + " load project servers without asking — reject one to keep it out."));
    const add = el("button", "modal-btn manage-small", "Add server…");
    add.addEventListener("click", openAddMcpDialog);
    bar.appendChild(add);
    body.appendChild(bar);
    if (!servers.length) { body.appendChild(el("div", "manage-empty", "No MCP servers configured.")); return; }
    servers.forEach((s) => {
      const row = el("div", "manage-row");
      const top = el("div", "manage-row-top");
      const st = MCP_STATUS[s.status] || MCP_STATUS.unknown;
      const dot = el("span", "manage-dot " + st[1]);
      dot.title = st[0];
      top.appendChild(dot);
      top.appendChild(el("span", "manage-name", s.name));
      if (s.transport) top.appendChild(manageBadge(s.transport, "muted"));
      const right = el("span", "manage-right");
      right.appendChild(manageBadge(s.scope, "scope", s.readOnly
        ? (s.scope === "plugin" ? "Comes from a plugin — managed with the plugin" : s.scope === "claude.ai" ? "A claude.ai connector — managed on claude.ai" : "Managed outside this panel")
        : (SCOPE_HINTS[s.scope] || "")));
      right.appendChild(manageBadge(st[0], st[1] === "ok" ? "on" : st[1] === "idle" ? "muted" : st[1]));
      top.appendChild(right);
      row.appendChild(top);
      const target = s.url || [s.command].concat(s.args || []).filter((x) => x != null && x !== "").join(" ") || s.target;
      if (target) row.appendChild(el("div", "manage-mono", target));
      const secrets = [];
      if ((s.envNames || []).length) secrets.push("env: " + s.envNames.join(", "));
      if ((s.headerNames || []).length) secrets.push("headers: " + s.headerNames.join(", "));
      if (secrets.length) row.appendChild(el("div", "manage-dim", secrets.join(" · ") + " (values hidden)"));
      if (s.detail) row.appendChild(el("div", "manage-row-error", s.detail));
      if (s.status === "needs-auth")
        row.appendChild(el("div", "manage-dim", "Sign in from a terminal: claude mcp login " + s.name));
      if (!s.readOnly) row.appendChild(mcpActions(s));
      body.appendChild(row);
    });
  }

  function mcpActions(s) {
    const bar = el("div", "manage-actions");
    const key = "mcp:" + s.scope + ":" + s.name;
    if (manageBusy[key]) { bar.appendChild(manageBadge("Working…", "muted")); return bar; }
    if (s.scope === "project") {
      // the CLI's own approval: .claude/settings.local.json, enabled-/disabledMcpjsonServers
      const approve = el("button", "modal-btn manage-small", "Approve");
      approve.title = "Allow it in the interactive CLI too (saved for this project on this computer)";
      approve.addEventListener("click", () => manageAction("mcp.approve", { name: s.name, approve: true }, key, s.name));
      const reject = el("button", "modal-btn manage-small", "Reject");
      reject.title = "Keep it out — no session on this computer loads it";
      reject.addEventListener("click", () => manageAction("mcp.approve", { name: s.name, approve: false }, key, s.name));
      bar.appendChild(approve);
      bar.appendChild(reject);
    }
    const remove = el("button", "modal-btn danger manage-small", "Remove…");
    remove.addEventListener("click", () => openConfirmModal({
      title: "Remove MCP server",
      message: "Remove “" + s.name + "” from the " + s.scope + " configuration?"
        + (s.scope === "project" ? "\n\nThis edits the workspace's .mcp.json — shared with everyone who uses the repository." : ""),
      confirmLabel: "Remove",
      danger: true,
      onConfirm: () => manageAction("mcp.remove", { name: s.name, scope: s.scope }, key, s.name),
    }));
    bar.appendChild(remove);
    return bar;
  }

  function openAddMcpDialog() {
    const remote = (v) => v.transport !== "stdio";
    openFormModal({
      title: "Add MCP server",
      fields: [
        { key: "name", label: "Name", placeholder: "shop-db" },
        { key: "transport", label: "Type", type: "select", value: "stdio",
          options: [["stdio", "Local command (stdio)"], ["http", "Remote URL (HTTP)"], ["sse", "Remote URL (SSE)"]] },
        { key: "command", label: "Command and arguments", placeholder: "npx -y @sample/shop-db-mcp --read-only",
          hint: "Quote an argument that contains spaces.", showIf: (v) => !remote(v) },
        { key: "env", label: "Environment variables (one KEY=value per line, optional)", type: "textarea", rows: 2,
          placeholder: "SHOP_DB_URL=postgres://…", showIf: (v) => !remote(v) },
        { key: "url", label: "URL", placeholder: "https://api.sampleshop.example/mcp", showIf: remote },
        { key: "headers", label: "Headers (one Name: value per line, optional)", type: "textarea", rows: 2,
          placeholder: "Authorization: Bearer …", showIf: remote },
        { key: "scope", label: "Available in", type: "select", value: "local", options: SCOPE_CHOICES },
      ],
      warning: "Local servers run with your rights on this computer. Values such as API keys are stored as plain text in the CLI's "
        + "configuration — for \"project\" in the workspace's .mcp.json, which is usually committed and shared with everyone on the repository.",
      confirmLabel: "Add",
      onSubmit: (v) => {
        const name = (v.name || "").trim();
        if (!/^[A-Za-z0-9_.-]+$/.test(name)) return "Give the server a name (letters, digits, - _ .).";
        if (remote(v)) {
          if (!/^https?:\/\//i.test((v.url || "").trim())) return "Enter the server's http(s) URL.";
          const h = parsePairs(v.headers, ":");
          if (h.error) return "Not a \"Name: value\" header: " + h.error;
          manageAction("mcp.addRemote", { name, transport: v.transport, url: v.url.trim(), headers: h.result, scope: v.scope }, "mcp:add", name);
        } else {
          const parts = splitArgs(v.command);
          if (!parts.length) return "Enter the command that starts the server.";
          const e = parsePairs(v.env, "=");
          if (e.error) return "Not a KEY=value line: " + e.error;
          manageAction("mcp.addStdio", { name, command: parts[0], args: parts.slice(1), env: e.result, scope: v.scope }, "mcp:add", name);
        }
      },
    });
  }

  function renderManageMarketplaces(body, data) {
    const list = data.list || [];
    const bar = el("div", "manage-filter");
    bar.appendChild(el("span", "manage-dim manage-grow", "A marketplace is a catalog of plugins — what Discover lists."));
    const add = el("button", "modal-btn manage-small", "Add marketplace…");
    add.addEventListener("click", () => openFormModal({
      title: "Add marketplace",
      fields: [
        { key: "source", label: "Source", placeholder: "owner/repo, a git or https URL, or a local folder",
          hint: "GitHub: owner/repo (optionally #branch). Local: a folder with .claude-plugin/marketplace.json." },
        { key: "scope", label: "Available in", type: "select", value: "user", options: SCOPE_CHOICES },
      ],
      warning: "Plugins from a marketplace can run code on this computer. Only add marketplaces you trust.",
      confirmLabel: "Add",
      onSubmit: (v) => {
        const source = (v.source || "").trim();
        if (!source) return "Enter where the marketplace lives.";
        manageAction("marketplace.add", { source, scope: v.scope }, "market:add", source);
      },
    }));
    bar.appendChild(add);
    body.appendChild(bar);
    if (manageBusy["market:add"]) body.appendChild(el("div", "manage-note", "Adding the marketplace… (it is cloned or read now)"));
    if (!list.length) { body.appendChild(el("div", "manage-empty", "No marketplaces configured.")); return; }
    list.forEach((m) => {
      const row = el("div", "manage-row");
      const top = el("div", "manage-row-top");
      top.appendChild(el("span", "manage-name", m.name));
      const right = el("span", "manage-right");
      if (m.source) right.appendChild(manageBadge(m.source, "muted"));
      const key = "market:" + m.name;
      if (manageBusy[key]) right.appendChild(manageBadge("Working…", "muted"));
      else {
        const upd = el("button", "modal-btn manage-small", "Update");
        upd.title = "Fetch the marketplace's latest catalog";
        upd.addEventListener("click", () => manageAction("marketplace.update", { name: m.name }, key, m.name));
        const rm = el("button", "modal-btn danger manage-small", "Remove…");
        rm.addEventListener("click", () => openConfirmModal({
          title: "Remove marketplace",
          message: "Remove “" + m.name + "”? Its plugins no longer show under Discover. Plugins you installed from it stay installed.",
          confirmLabel: "Remove",
          danger: true,
          onConfirm: () => manageAction("marketplace.remove", { name: m.name }, key, m.name),
        }));
        right.appendChild(upd);
        right.appendChild(rm);
      }
      top.appendChild(right);
      row.appendChild(top);
      if (m.origin) row.appendChild(el("div", "manage-mono", m.origin));
      body.appendChild(row);
    });
  }

  // -------------------------------------------------------------------------
  // Header buttons
  // -------------------------------------------------------------------------
  // History and archive: the same panel over different chats — search on top, a click loads a chat into the strip (far
  // left). The history lists what the strip does not show and can archive; the archive can delete.
  let chatsPanel = { kind: "", el: null, sessions: null, archived: 0, query: "", hitsFor: null, hits: new Map() }; // hits: session id → snippet
  $("btn-history").addEventListener("click", () => openChatsPanel("history"));
  $("btn-archive").addEventListener("click", () => openChatsPanel("archive"));

  function openChatsPanel(kind, query) {
    const archive = kind === "archive";
    const pop = el("div", "popover history-panel");
    const search = document.createElement("input");
    search.type = "search";
    search.className = "history-search";
    search.placeholder = archive ? "Search the archive…" : "Search chats…";
    search.setAttribute("aria-label", search.placeholder.replace("…", ""));
    search.spellcheck = false;
    search.value = query || "";
    let timer = 0;
    const find = () => { if (chatsPanel.query.length >= 2) post(archive ? "archive.search" : "session.search", { query: chatsPanel.query }); };
    search.addEventListener("input", () => {
      chatsPanel.query = search.value.trim();
      refreshChatsPanel(); // titles right away, what was written in the chats after the host's answer
      clearTimeout(timer);
      timer = setTimeout(find, 200);
    });
    search.addEventListener("keydown", (e) => {
      if (e.key !== "Enter" && e.key !== "ArrowDown") return;
      e.preventDefault();
      const first = pop.querySelector(".history-item");
      if (first && e.key === "Enter") first.click();
      else if (first) first.focus();
    });
    pop.appendChild(search);
    const list = el("div", "history-list");
    list.appendChild(el("div", "history-empty", "Loading…"));
    pop.appendChild(list);
    const more = el("button", "history-more");
    more.type = "button";
    more.hidden = true;
    more.addEventListener("click", () => openChatsPanel("archive", chatsPanel.query));
    pop.appendChild(more);
    openPopover($(archive ? "btn-archive" : "btn-history"), pop, { align: archive ? "end" : "start", grow: true });
    chatsPanel = { kind, el: pop, sessions: null, archived: 0, query: search.value.trim(), hitsFor: null, hits: new Map() };
    search.focus();
    post(archive ? "archive.listRequest" : "session.listRequest", {});
    find();
  }

  function onChatList(kind, sessions, archived) {
    if (chatsPanel.kind !== kind) return;
    chatsPanel.sessions = sessions;
    chatsPanel.archived = archived;
    if (chatsPanel.query.length >= 2 && chatsPanel.hitsFor === chatsPanel.query) // the list changed under a search
      post(kind === "archive" ? "archive.search" : "session.search", { query: chatsPanel.query });
    refreshChatsPanel();
  }

  function onChatMatches(kind, m) {
    if (chatsPanel.kind !== kind) return;
    chatsPanel.hitsFor = m.query;
    chatsPanel.hits = new Map((m.hits || []).map((h) => [h.id, h.snippet]));
    refreshChatsPanel();
  }

  /** Appends text to node with every occurrence of query marked. */
  function appendMarked(node, text, query) {
    const lower = text.toLowerCase(), q = query.toLowerCase();
    let from = 0;
    for (let at = q ? lower.indexOf(q) : -1; at >= 0; at = lower.indexOf(q, from)) {
      node.appendChild(document.createTextNode(text.slice(from, at)));
      node.appendChild(el("mark", "hi-mark", text.slice(at, at + q.length)));
      from = at + q.length;
    }
    node.appendChild(document.createTextNode(text.slice(from)));
    return node;
  }

  function refreshChatsPanel() {
    const p = chatsPanel;
    if (!p.el || !openOverlay || openOverlay.el !== p.el || !p.sessions) return;
    const archive = p.kind === "archive";
    const list = p.el.querySelector(".history-list");
    const focused = list.contains(document.activeElement) && document.activeElement.closest(".history-item");
    const focusedId = focused ? focused.dataset.id : null, scroll = list.scrollTop;
    list.innerHTML = "";
    const query = p.query, q = query.toLowerCase();
    const hits = p.hitsFor === query ? p.hits : new Map();
    const inStrip = (s) => archive ? null : tabs.find((x) => x.sessionId === s.id) || null;
    let sessions = q
      ? p.sessions.filter((s) => (s.title || "").toLowerCase().indexOf(q) >= 0 || (s.preview || "").toLowerCase().indexOf(q) >= 0 || hits.has(s.id))
      : p.sessions.filter((s) => { const tab = inStrip(s); return !tab || !tab.fits; });
    if (!archive && !q) { // what the strip has no room for comes first, in its order
      const place = (s) => { const tab = inStrip(s); return tab ? tabs.indexOf(tab) : tabs.length; };
      sessions = sessions.map((s, i) => [s, i]).sort((a, b) => place(a[0]) - place(b[0]) || a[1] - b[1]).map((x) => x[0]);
    }
    const more = p.el.querySelector(".history-more");
    more.hidden = archive || !p.archived;
    more.textContent = (q ? "Search the archive, too" : "Archive") + " (" + p.archived + ")…";
    if (!sessions.length) {
      const waiting = q.length >= 2 && p.hitsFor !== query;
      list.appendChild(el("div", "history-empty", waiting ? "Searching…" : q ? "No chat contains “" + query + "”."
        : archive ? "The archive is empty. Chats without activity move here by themselves — when, is set in Advanced options."
        : p.sessions.length ? "All your chats are in the header." : "No other chats yet."));
      openOverlay.reposition();
      return;
    }
    sessions.forEach((s) => {
      const tab = inStrip(s), shown = tab && tab.fits;
      // A div (not a button) so the action button can nest inside without invalid markup.
      const item = el("div", "history-item" + (tab && tab === activeTab ? " active" : ""));
      item.dataset.id = s.id;
      item.tabIndex = 0;
      const top = el("div", "hi-top");
      top.appendChild(appendMarked(el("span", "hi-title"), s.title || "Untitled", query));
      if (shown) {
        const badge = el("span", "hi-tab", "open");
        badge.title = "In the header already — click to switch to it";
        top.appendChild(badge);
      }
      top.appendChild(el("span", "hi-time", relativeTime(s.updatedAt)));
      if (!shown) {
        const act = el("button", "hi-btn" + (archive ? " danger" : ""));
        act.type = "button";
        act.title = archive ? "Delete for good" : "Move to the archive";
        act.setAttribute("aria-label", act.title);
        act.appendChild(archive ? iconTrash() : iconArchive());
        act.addEventListener("click", (e) => {
          e.stopPropagation();
          if (archive) confirmDeleteChat(s);
          else post("chat.archive", { sessionId: s.id });
        });
        top.appendChild(act);
      }
      item.appendChild(top);
      const preview = (q && hits.get(s.id)) || s.preview;
      if (preview) item.appendChild(appendMarked(el("div", "hi-preview"), preview, query));
      item.addEventListener("keydown", (e) => {
        if (e.target !== item) return;
        if (e.key === "Enter") { e.preventDefault(); item.click(); }
        const next = e.key === "ArrowDown" ? item.nextElementSibling : e.key === "ArrowUp" ? item.previousElementSibling : null;
        if (next) { e.preventDefault(); next.focus(); }
      });
      item.addEventListener("click", () => {
        closeAllOverlays();
        if (shown) { selectTab(tab); return; }
        focusNextChat = true;
        post("session.load", { sessionId: s.id });
      });
      list.appendChild(item);
      if (s.id === focusedId) item.focus({ preventScroll: true });
    });
    list.scrollTop = scroll;
    openOverlay.reposition();
  }

  $("btn-new").addEventListener("click", () => {
    focusNextChat = true;
    post("chat.new", {});
  });

  // Fonts (settings window → Fonts; host → font.state): "chat" (the UI row) = --font-chat (all text that isn't code: transcript, tool-card heads,
  // todos, notes, prompt box, chips, hints, dialogs), "code" = --font-code (code blocks, inline code, diffs,
  // tool input/output, console). Each has a font id and a size (0 = default). The user's
  // own fonts are added in the settings window; the host sends their names (custom) and, for the ones in
  // use, their files as data URIs (faces) to register as FontFace.
  const BUILTIN_FONTS = [
    ["default", "Default", null], // UI: Segoe UI chrome + Cascadia text (the stylesheet); Code: Cascadia
    ["cascadia", "Cascadia Code", '"Cascadia Code", "Cascadia Mono", Consolas, monospace'],
    ["roboto", "Roboto", 'Roboto, "Segoe UI", sans-serif'],
    ["arial", "Arial", "Arial, Helvetica, sans-serif"],
    ["times", "Times New Roman", '"Times New Roman", Times, serif'],
  ];
  const fontFaces = {}; // custom id → { family, face }
  state.fonts = { chat: { font: "default", scale: 100 }, code: { font: "default", scale: 100 }, custom: [] };

  /** The CSS font stack for a font id; null = "default" (leave the stylesheet's own fonts in place). */
  function fontStack(id) {
    const builtIn = BUILTIN_FONTS.find((f) => f[0] === id);
    if (builtIn) return builtIn[2];
    const face = fontFaces[id];
    return face ? '"' + face.family + '", "Cascadia Code", Consolas, monospace' : null;
  }

  function registerFontFace(id, dataUri) {
    if (fontFaces[id]) return;
    const family = "AstroFont" + (Object.keys(fontFaces).length + 1);
    try {
      const face = new FontFace(family, "url(" + dataUri + ")");
      document.fonts.add(face);
      face.load().catch(() => {}); // a broken file falls back to the rest of the stack
      fontFaces[id] = { family, face };
    } catch (e) { /* invalid font → stack fallback */ }
  }

  function applyFontState(m) {
    const faces = m.faces || {};
    Object.keys(faces).forEach((id) => registerFontFace(id, faces[id]));
    state.fonts = {
      chat: m.chat || state.fonts.chat,
      code: m.code || state.fonts.code,
      custom: m.custom || state.fonts.custom,
    };
    applyFonts();
  }

  function applyFonts() {
    const rs = document.documentElement.style;
    const chat = state.fonts.chat, code = state.fonts.code;
    // "UI" (target chat) = the whole panel: the text font (--font-chat) and the chrome font (--font-ui:
    // title, menus, buttons, statusbar). "Default" keeps both stylesheet fonts.
    const uiStack = fontStack(chat.font);
    ["--font-chat", "--font-ui"].forEach((v) => uiStack ? rs.setProperty(v, uiStack) : rs.removeProperty(v));
    const codeStack = fontStack(code.font);
    if (codeStack) rs.setProperty("--font-code", codeStack); else rs.removeProperty("--font-code");
    const factor = (s) => (s > 0 && s !== 100 ? String(s / 100) : null);
    const ui = factor(chat.scale), cd = factor(code.scale);
    if (ui) rs.setProperty("--fs-ui", ui); else rs.removeProperty("--fs-ui");
    if (cd) rs.setProperty("--fs-code", cd); else rs.removeProperty("--fs-code");
  }

  // Accent-color picker: preset swatches + a native custom color input. Choosing one applies
  // it instantly (applyAccent) and persists it host-side (accent.set). "Default" clears it.
  function buildAccentPicker() {
    const PRESETS = [
      ["", "Default"],
      ["#8d5fc7", "Purple"],
      ["#4f8cf0", "Blue"],
      ["#2bb3a3", "Teal"],
      ["#5aa469", "Green"],
      ["#d9a23f", "Amber"],
      ["#d97757", "Clay"],
      ["#c45fa0", "Magenta"],
    ];
    const wrap = el("div", "accent-swatches");
    let colorInput = null;
    function refreshActive() {
      wrap.querySelectorAll(".accent-swatch").forEach((s) =>
        s.classList.toggle("active", (s.dataset.color || "") === (state.accent || "")));
    }
    function selectAccent(hex) {
      applyAccent(hex);
      post("accent.set", { color: state.accent });
      refreshActive();
      if (colorInput && state.accent) colorInput.value = state.accent;
    }
    PRESETS.forEach(([hex, label]) => {
      const sw = el("button", "accent-swatch" + (hex === "" ? " accent-default" : ""));
      sw.dataset.color = hex;
      sw.title = label;
      sw.setAttribute("aria-label", label);
      if (hex) sw.style.background = hex;
      sw.addEventListener("click", () => selectAccent(hex));
      wrap.appendChild(sw);
    });
    // custom color — native picker behind a "+" tile
    const custom = el("label", "accent-swatch accent-custom");
    custom.title = "Custom…";
    colorInput = document.createElement("input");
    colorInput.type = "color";
    colorInput.value = state.accent || "#8d5fc7";
    colorInput.addEventListener("input", () => selectAccent(colorInput.value));
    custom.appendChild(colorInput);
    custom.appendChild(el("span", "accent-custom-glyph", "+"));
    wrap.appendChild(custom);
    refreshActive();
    return wrap;
  }

  // -------------------------------------------------------------------------
  // Sign-in (auth.*) — the host runs `claude auth login` (docs/NOTES.md "Sign-in"). The dialog offers both of the
  // CLI's ways in: "Open sign-in page" opens a URL that reports back to the CLI by itself (this PC), and a QR
  // code / link for another device, whose page shows a code to paste here. Its own element in #overlay-layer
  // (like the plugins sheet), so a tab switch or a popover does not close it; Esc / Cancel does (auth.cancel).
  // -------------------------------------------------------------------------
  let loginUi = null; // { backdrop, statusEl, openBtn, qr, qrWrap, copyBtn, codeInput, codeBtn, consoleBtn, console, manualUrl }

  const LOGIN_STATUS = {
    starting: "Starting the sign-in…",
    waiting: "Waiting for you to confirm in the browser — this closes by itself.",
    verifying: "Checking the sign-in…",
  };

  function startLogin(consoleMode) {
    openLoginDialog(!!consoleMode);
    post("auth.login", { console: !!consoleMode });
  }

  function openLoginDialog(consoleMode) {
    if (loginUi) { // again, or with the other kind of account: the old link and code are void
      setLoginFailed(false);
      loginUi.openBtn.disabled = true;
      loginUi.manualUrl = "";
      loginUi.codeInput.value = "";
      showLoginLink();
      applyLoginMode(consoleMode);
      setLoginStatus("starting");
      return;
    }
    const backdrop = el("div", "modal-backdrop login-backdrop");
    const modal = el("div", "modal login-modal");
    modal.setAttribute("role", "dialog");
    modal.setAttribute("aria-label", "Sign in to Claude");
    modal.appendChild(el("div", "modal-title", "Sign in to Claude"));
    const intro = el("div", "modal-body login-intro");
    modal.appendChild(intro);

    const openBtn = el("button", "modal-btn primary login-open", "Open sign-in page");
    openBtn.type = "button";
    openBtn.disabled = true;
    openBtn.title = "Opens the sign-in page in your browser. Confirm there — this dialog closes by itself.";
    openBtn.addEventListener("click", () => {
      if (loginUi.failed) startLogin(loginUi.console); // the CLI process is gone — a fresh attempt needs a new one
      else post("auth.open", {});
    });
    modal.appendChild(openBtn);

    // another device: QR + the code the page shows afterwards
    const other = el("div", "login-other");
    const qrWrap = el("div", "login-qr-wrap");
    const qr = document.createElement("canvas");
    qr.className = "remote-qr login-qr";
    qr.width = 140; // 3 px per module for the CLI's link (~80 characters)
    qr.height = 140;
    qr.hidden = true;
    qr.title = "Scan with your phone";
    qrWrap.appendChild(qr);
    other.appendChild(qrWrap);
    const otherText = el("div", "login-other-text");
    otherText.appendChild(el("div", "login-other-title", "On another device"));
    const otherHint = el("div", "login-other-hint", "");
    otherText.appendChild(otherHint);
    const codeRow = el("div", "login-code-row");
    const codeInput = document.createElement("input");
    codeInput.type = "text";
    codeInput.className = "modal-input login-code";
    codeInput.placeholder = "Paste the code";
    codeInput.spellcheck = false;
    codeInput.autocomplete = "off";
    const codeBtn = el("button", "modal-btn login-code-btn", "Sign in");
    codeBtn.type = "button";
    codeBtn.disabled = true;
    const submitCode = () => {
      const code = codeInput.value.trim();
      if (!code || codeInput.disabled) return;
      post("auth.code", { code });
      setLoginStatus("verifying");
    };
    codeInput.addEventListener("input", () => { codeBtn.disabled = codeInput.disabled || !codeInput.value.trim(); });
    codeInput.addEventListener("keydown", (e) => { if (e.key === "Enter") { e.preventDefault(); submitCode(); } });
    codeBtn.addEventListener("click", submitCode);
    codeRow.appendChild(codeInput);
    codeRow.appendChild(codeBtn);
    otherText.appendChild(codeRow);
    const copyBtn = el("button", "login-link-btn", "Copy link");
    copyBtn.type = "button";
    copyBtn.hidden = true;
    copyBtn.addEventListener("click", () => {
      if (!loginUi || !loginUi.manualUrl) return;
      copyText(loginUi.manualUrl);
      copyBtn.textContent = "Copied";
      setTimeout(() => { copyBtn.textContent = "Copy link"; }, 1500);
    });
    otherText.appendChild(copyBtn);
    other.appendChild(otherText);
    modal.appendChild(other);

    const statusEl = el("div", "login-status");
    modal.appendChild(statusEl);

    const actions = el("div", "modal-actions login-actions");
    const consoleBtn = el("button", "login-link-btn login-console", "");
    consoleBtn.type = "button";
    consoleBtn.addEventListener("click", () => startLogin(!loginUi.console));
    actions.appendChild(consoleBtn);
    const cancel = el("button", "modal-btn", "Cancel");
    cancel.type = "button";
    cancel.addEventListener("click", () => closeLoginDialog(true));
    actions.appendChild(cancel);
    modal.appendChild(actions);

    backdrop.appendChild(modal);
    backdrop.addEventListener("mousedown", (e) => { if (e.target === backdrop) closeLoginDialog(true); });
    modal.addEventListener("keydown", (e) => {
      if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); closeLoginDialog(true); }
    });
    overlayLayer.appendChild(backdrop);
    loginUi = { backdrop, intro, statusEl, openBtn, qr, qrWrap, otherHint, copyBtn, codeInput, codeBtn, consoleBtn,
      console: consoleMode, manualUrl: "", failed: false };
    showLoginLink();
    applyLoginMode(consoleMode);
    setLoginStatus("starting");
    openBtn.focus();
  }

  /** The link for another device: QR code and copy button, as far as there is one (yet). */
  function showLoginLink() {
    const url = loginUi.manualUrl;
    loginUi.qr.hidden = true;
    if (url) drawQr(loginUi.qr, url); // stays hidden when the link is too long for a code
    loginUi.qrWrap.hidden = !!url && loginUi.qr.hidden;
    loginUi.copyBtn.hidden = !url;
    loginUi.otherHint.textContent = (loginUi.qrWrap.hidden ? "Copy the link" : "Scan the code (or copy the link)")
      + ", sign in there, then paste the code the page shows:";
  }

  /** After an error the CLI is gone: the main button starts over, a code has nobody to go to. */
  function setLoginFailed(failed) {
    loginUi.failed = failed;
    loginUi.openBtn.textContent = failed ? "Try again" : "Open sign-in page";
    loginUi.codeInput.disabled = failed;
    loginUi.codeBtn.disabled = failed || !loginUi.codeInput.value.trim();
  }

  function applyLoginMode(consoleMode) {
    if (!loginUi) return;
    loginUi.console = consoleMode;
    loginUi.intro.textContent = consoleMode
      ? "Sign in with your Anthropic Console account — usage is billed through the API."
      : "Sign in with your Claude account (Pro, Max, Team or Enterprise).";
    loginUi.consoleBtn.textContent = consoleMode
      ? "Use a Claude subscription instead"
      : "Use an Anthropic Console account (API billing) instead";
  }

  function setLoginStatus(stateName, message) {
    if (!loginUi) return;
    const error = stateName === "error";
    loginUi.statusEl.classList.toggle("error", error);
    loginUi.statusEl.textContent = error
      ? "Sign-in failed: " + (message || "unknown error")
      : (message || LOGIN_STATUS[stateName] || "");
  }

  function closeLoginDialog(cancel) {
    if (!loginUi) return;
    loginUi.backdrop.remove();
    loginUi = null;
    if (cancel) post("auth.cancel", {});
  }

  /** host→web auth.login: progress of `claude auth login`. */
  function onAuthLogin(m) {
    const s = m.state || "";
    if (s === "cancelled") { closeLoginDialog(false); return; }
    if (s === "done") {
      closeLoginDialog(false);
      showNotify({ level: "info", message: m.message || "Signed in.", autoClose: 5000 });
      return;
    }
    if (!loginUi) openLoginDialog(!!m.console);
    applyLoginMode(!!m.console);
    if (m.manualUrl && m.manualUrl !== loginUi.manualUrl) {
      loginUi.manualUrl = m.manualUrl;
      showLoginLink();
    }
    if (s !== "verifying") loginUi.openBtn.disabled = !m.hasLink;
    setLoginFailed(s === "error");
    if (s === "error") loginUi.openBtn.disabled = false;
    setLoginStatus(s, m.message);
  }

  /** host→web auth.required (a tab's turn failed: not signed in / login expired) → a card with one click to fix it. */
  function onAuthRequired(m) {
    const card = el("div", "auth-card");
    card.appendChild(el("div", "auth-card-title", "Claude is not signed in"));
    card.appendChild(el("div", "auth-card-text",
      (m.message ? m.message.replace(/\s*·?\s*Please run \/login\.?/i, "") + " — " : "")
      + "your login is missing or has expired. Sign in again, then send your prompt once more."));
    const btn = el("button", "modal-btn primary auth-card-btn", "Sign in again");
    btn.type = "button";
    btn.addEventListener("click", () => startLogin(false));
    card.appendChild(btn);
    appendNode(card);
    if (isActiveTab()) startLogin(false); // straight into the dialog — the quickest way back
  }

  function confirmLogout() {
    const a = state.account || {};
    openConfirmModal({
      title: "Sign out",
      message: "Sign out of Claude (" + (a.email || "this account") + ")? This signs the Claude Code CLI out on this PC — "
        + "in the terminal too. You can sign in again any time.",
      confirmLabel: "Sign out",
      danger: true,
      onConfirm: () => post("auth.logout", {}),
    });
  }

  // ---- standalone app: the open folder (gear popover; Visual Studio sends no folder.state) ----
  let folderState = null;       // { folder, recent: [path] }
  let folderListOpen = false;   // the recent folders are unfolded
  function applyFolderState(m) {
    folderState = { folder: m.folder || "", recent: m.recent || [] };
    const shown = document.querySelector(".folder-section");
    if (shown) shown.replaceWith(buildFolderSection());
  }
  function folderName(path) { return path.replace(/[\\/]+$/, "").split(/[\\/]/).pop() || path; }
  function folderInfo(path) {
    const info = el("span", "folder-info");
    info.appendChild(el("span", "folder-name", folderName(path)));
    info.appendChild(el("span", "folder-path", path));
    return info;
  }
  function buildFolderSection() {
    const wrap = el("div", "folder-section");
    wrap.appendChild(el("div", "appearance-title", "Workspace"));
    const run = (type, payload) => () => { closeAllOverlays(); post(type, payload || {}); };

    const recent = folderState.recent;
    const current = el("div", "folder-current");
    const reveal = el("button", "folder-reveal");
    reveal.title = folderState.folder + "\nShow in Explorer";
    reveal.appendChild(folderInfo(folderState.folder));
    reveal.addEventListener("click", run("folder.reveal"));
    current.appendChild(reveal);
    wrap.appendChild(current);
    if (recent.length) {
      const list = el("div", "folder-recent");
      recent.forEach((path) => {
        const b = el("button", "menu-item folder-item");
        b.title = path;
        b.appendChild(folderInfo(path));
        b.addEventListener("click", run("folder.open", { path }));
        list.appendChild(b);
      });
      wrap.appendChild(list);
      const chevron = el("button", "folder-chevron");
      chevron.appendChild(el("span", "", "▾"));
      chevron.title = "Recent workspaces";
      chevron.setAttribute("aria-label", "Recent workspaces");
      current.appendChild(chevron);
      const show = () => {
        list.hidden = !folderListOpen;
        chevron.setAttribute("aria-expanded", folderListOpen ? "true" : "false");
      };
      chevron.addEventListener("click", (e) => {
        e.stopPropagation();
        folderListOpen = !folderListOpen;
        show();
        if (openOverlay && openOverlay.reposition) openOverlay.reposition();
      });
      show();
    }

    [["Change workspace…", "folder.change", "Ctrl+O"], ["New window", "folder.newWindow", "Ctrl+Shift+N"]]
      .forEach(([label, type, keys]) => {
        const b = el("button", "menu-item appearance-options-link", label);
        b.appendChild(el("span", "mi-sub", keys));
        b.addEventListener("click", run(type));
        wrap.appendChild(b);
      });
    wrap.appendChild(el("div", "appearance-divider"));
    return wrap;
  }
  document.addEventListener("keydown", (e) => {
    if (!folderState || !e.ctrlKey || e.altKey || e.metaKey) return;
    const key = e.key.toLowerCase();
    const type = key === "o" && !e.shiftKey ? "folder.change" : key === "n" && e.shiftKey ? "folder.newWindow" : "";
    if (!type) return;
    e.preventDefault(); // else the browser's own dialog / window
    if (!e.repeat) post(type, {});
  });

  // the gear popover's account section
  function buildAccountSection() {
    const wrap = el("div", "account-section");
    wrap.appendChild(el("div", "appearance-title", "Account"));
    const a = state.account || {};
    const row = el("div", "account-row");
    const info = el("div", "account-info");
    if (state.loggedIn) {
      const who = a.email || (a.mode === "apiKey" ? "API key" : a.mode === "provider" ? (a.provider || "Cloud provider") : "Signed in");
      info.appendChild(el("div", "account-who", who));
      const details = [a.org, a.plan ? a.plan.charAt(0).toUpperCase() + a.plan.slice(1) + " plan" : ""].filter(Boolean).join(" · ");
      if (details) info.appendChild(el("div", "account-details", details));
      if (a.mode === "apiKey" && !a.canLogout) info.appendChild(el("div", "account-details", "From ANTHROPIC_API_KEY or the CLI settings"));
    } else {
      info.appendChild(el("div", "account-who", a.noCli ? "Claude CLI not found" : "Not signed in"));
    }
    row.appendChild(info);
    if (!state.loggedIn && !a.noCli) {
      const b = el("button", "modal-btn primary account-btn", "Sign in");
      b.addEventListener("click", () => { closeAllOverlays(); startLogin(false); });
      row.appendChild(b);
    } else if (a.canLogout) {
      const b = el("button", "modal-btn account-btn", "Sign out");
      b.title = "Sign the Claude Code CLI out on this PC (claude auth logout) — also affects the terminal";
      b.addEventListener("click", () => { closeAllOverlays(); confirmLogout(); });
      row.appendChild(b);
    }
    wrap.appendChild(row);
    wrap.appendChild(el("div", "appearance-divider"));
    return wrap;
  }

  $("btn-settings").addEventListener("click", function () {
    const pop = el("div", "popover appearance-pop");
    if (folderState) {
      folderListOpen = false;
      pop.appendChild(buildFolderSection());
      post("folder.refresh"); // other windows may have opened folders meanwhile
    }
    pop.appendChild(buildAccountSection());
    pop.appendChild(el("div", "appearance-title", "Appearance"));
    const seg = el("div", "segmented");
    [["dark", "Dark"], ["light", "Light"], ["auto", "Auto"]].forEach(([mode, label]) => {
      const b = el("button", "seg-btn" + (state.themeMode === mode ? " active" : ""), label);
      b.addEventListener("click", () => {
        state.themeMode = mode;
        seg.querySelectorAll(".seg-btn").forEach((x) => x.classList.remove("active"));
        b.classList.add("active");
        post("theme.setMode", { mode });
      });
      seg.appendChild(b);
    });
    pop.appendChild(seg);

    // Accent color — custom brand color (persisted host-side, applied as :root overrides)
    pop.appendChild(el("div", "appearance-title appearance-title-2", "Accent color"));
    pop.appendChild(buildAccentPicker());

    // Syntax theme — colors of code blocks
    pop.appendChild(el("div", "appearance-title appearance-title-2", "Syntax theme"));
    pop.appendChild(buildSyntaxPicker());

    // Verbosity — controls how much of each turn the transcript shows
    pop.appendChild(el("div", "appearance-title appearance-title-2", "Verbosity"));
    const segV = el("div", "segmented");
    const VERBOSITY_HINTS = {
      compact: "Only what needs you: approvals, questions and running commands. Finished tool calls, thinking and notes are hidden.",
      normal: "Shows everything; thinking and tool cards collapsed (click to expand).",
      detailed: "Shows everything with thinking and tool cards (input/output) expanded.",
    };
    const vHint = el("div", "mm-hint", VERBOSITY_HINTS[state.verbosity] || VERBOSITY_HINTS.normal);
    [["compact", "Compact"], ["normal", "Normal"], ["detailed", "Detailed"]].forEach(([level, label]) => {
      const b = el("button", "seg-btn" + (state.verbosity === level ? " active" : ""), label);
      b.addEventListener("click", () => {
        state.verbosity = level;
        segV.querySelectorAll(".seg-btn").forEach((x) => x.classList.remove("active"));
        b.classList.add("active");
        vHint.textContent = VERBOSITY_HINTS[level] || VERBOSITY_HINTS.normal;
        applyVerbosity();
        post("verbosity.set", { level });
      });
      segV.appendChild(b);
    });
    pop.appendChild(segV);
    pop.appendChild(vHint);

    // NOTE: no checkpoint toggle here — checkpoints (on/off, retention, disk usage) live in the
    // settings window under "Checkpoints (rewind)"; a change there arrives as checkpoint.settings.

    // Footer: opens the host-side settings window (all options) via options.open
    pop.appendChild(el("div", "appearance-divider"));
    const manageBtn = el("button", "menu-item appearance-options-link", "Plugins, skills & MCP…");
    manageBtn.addEventListener("click", () => openManagePanel());
    pop.appendChild(manageBtn);
    const optBtn = el("button", "menu-item appearance-options-link", "Advanced options…");
    optBtn.addEventListener("click", () => { closeAllOverlays(); post("options.open", {}); });
    pop.appendChild(optBtn);

    // Changelog — opens the GitHub CHANGELOG in the system browser (target=_blank → host opens it)
    const CHANGELOG_URL = "https://github.com/finex7070/CodeAstrogator/blob/main/CHANGELOG.md";
    const clBtn = el("button", "menu-item appearance-options-link", "Changelog…");
    clBtn.addEventListener("click", () => { closeAllOverlays(); window.open(CHANGELOG_URL, "_blank", "noopener"); });
    pop.appendChild(clBtn);

    // Installed extension version (from session.init) — so the user knows what they're running.
    if (appVersion) pop.appendChild(el("div", "appearance-version", "Version " + appVersion));

    openPopover(this, pop, { align: "end", grow: true }); // as tall as the panel allows, scrolls only when it must
  });

  // -------------------------------------------------------------------------
  // + menu
  // -------------------------------------------------------------------------
  $("btn-plus").addEventListener("click", function () {
    const pop = el("div", "popover");
    const items = [
      ["Add file…", () => post("attach.files", {})],          // host opens a file picker
      ["Add context…", () => insertAtCaret("@")],             // opens the @-file autocomplete
      ["Browse the web", () => insertAtCaret("@browser:")],
    ];
    items.forEach(([label, fn]) => {
      const b = el("button", "menu-item", label);
      b.addEventListener("click", () => { closeAllOverlays(); fn(); });
      pop.appendChild(b);
    });
    openPopover(this, pop, { align: "start", side: "top" });
  });

  // -------------------------------------------------------------------------
  // / menu (toolbar button)
  // -------------------------------------------------------------------------
  $("btn-slash").addEventListener("click", function () {
    const pop = el("div", "popover");
    SLASH_COMMANDS.forEach((c) => {
      const b = el("button", "menu-item");
      b.appendChild(el("span", null, c.command));
      if (c.desc) b.appendChild(el("span", "mi-sub", c.desc));
      b.addEventListener("click", () => { closeAllOverlays(); runSlash(c.command); }); // (/logout opens a dialog)
      pop.appendChild(b);
    });
    openPopover(this, pop, { align: "start", side: "top" });
  });

  const REMOTE_SLASH_HINT = "Slash commands act on the local session — they are locked while Remote Control is active.";
  // answered without a CLI turn — these don't have to wait for the running one
  const SLASH_NO_TURN = ["/clear", "/help", "/login", "/logout"];

  function runSlash(command) {
    if (state.remoteActive) { showNotify({ level: "info", message: REMOTE_SLASH_HINT, autoClose: 6000 }); return; }
    if (isTurnActive() && SLASH_NO_TURN.indexOf(command) < 0) { queueSlash(command); return; }
    if (command === "/login") startLogin(false);           // the sign-in dialog (host: claude auth login)
    else if (command === "/logout") confirmLogout();
    else post("slash.run", { command });
    if (input.value.trim().startsWith("/")) { unqueueForEdit(); input.value = ""; autoGrow(); updateSendEnabled(); }
  }

  /** During a turn: the command takes the composer's one queue slot and runs when the turn is done. */
  function queueSlash(command) {
    const draft = input.value.trim();
    if (state.queued || (draft && !/^\/\S*$/.test(draft))) { // never overwrite what the user wrote
      showNotify({
        level: "info",
        message: "Claude is still working and the input already holds " + (state.queued ? "a queued prompt" : "a draft")
          + " — " + command + " was not queued.",
        autoClose: 6000,
      });
      return;
    }
    input.value = command;
    T.slashCommand = command;
    autoGrow();
    queuePrompt();
  }

  // -------------------------------------------------------------------------
  // Slash autocomplete in textarea
  // -------------------------------------------------------------------------
  let slashAutocompleteOpen = false;
  let slashAutoEl = null;
  let slashAutoItems = [];
  let slashAutoIndex = 0;

  function slashMatches(text) {
    if (text[0] !== "/" || text.indexOf("\n") !== -1) return [];
    const filter = text.toLowerCase();
    return SLASH_COMMANDS.filter((c) => c.command.toLowerCase().startsWith(filter));
  }

  function maybeOpenSlashAutocomplete() {
    const matches = state.remoteActive ? [] : slashMatches(input.value); // remote: locked, the composer says why
    if (matches.length) openSlashAutocomplete(matches);
    else closeSlashAutocomplete();
  }

  function openSlashAutocomplete(matches) {
    slashAutoItems = matches;
    slashAutoIndex = 0;
    if (!slashAutoEl) {
      slashAutoEl = el("div", "popover autocomplete");
      overlayLayer.appendChild(slashAutoEl);
    }
    slashAutoEl.innerHTML = "";
    matches.forEach((c, idx) => {
      const b = el("button", "menu-item" + (idx === 0 ? " active" : ""));
      b.appendChild(el("span", null, c.command));
      if (c.desc) b.appendChild(el("span", "mi-sub", c.desc));
      b.addEventListener("mousedown", (e) => { e.preventDefault(); selectAutocomplete(idx); });
      slashAutoEl.appendChild(b);
    });
    slashAutocompleteOpen = true;
    positionPopover($("btn-slash"), slashAutoEl, { align: "start", side: "top" });
  }

  function closeSlashAutocomplete() {
    if (slashAutoEl) { slashAutoEl.remove(); slashAutoEl = null; }
    slashAutocompleteOpen = false;
    slashAutoItems = [];
  }

  function selectAutocomplete(idx) {
    const c = slashAutoItems[idx];
    if (!c) return;
    closeSlashAutocomplete();
    runSlash(c.command);
  }

  function handleAutocompleteKey(e) {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      slashAutoIndex = (slashAutoIndex + 1) % slashAutoItems.length;
      refreshAutoActive(); return true;
    }
    if (e.key === "ArrowUp") {
      e.preventDefault();
      slashAutoIndex = (slashAutoIndex - 1 + slashAutoItems.length) % slashAutoItems.length;
      refreshAutoActive(); return true;
    }
    if (e.key === "Enter") {
      e.preventDefault();
      selectAutocomplete(slashAutoIndex); return true;
    }
    if (e.key === "Escape") {
      e.preventDefault();
      closeSlashAutocomplete(); return true;
    }
    return false;
  }
  function refreshAutoActive() {
    if (!slashAutoEl) return;
    const items = slashAutoEl.querySelectorAll(".menu-item");
    items.forEach((it, i) => it.classList.toggle("active", i === slashAutoIndex));
  }

  // -------------------------------------------------------------------------
  // @-mention file autocomplete ("Add context")
  // -------------------------------------------------------------------------
  let atAutoOpen = false;
  let atAutoEl = null;
  let atAutoItems = [];
  let atAutoIndex = 0;
  let atSession = false; // an "@…" is being typed
  let atQuery = null;    // what the host was asked for last (files.search); its answer carries atSeq
  let atSeq = 0;
  let atStale = false;   // that answer is still missing: the open list belongs to the text before
  let atPickWhenFresh = false; // Enter came first → take the best hit as soon as it is there
  let atCaret = -1;      // caret position the open list belongs to

  /** The "@…" fragment the caret stands in: { start, end, query }, or null. A path with spaces is written
      @"…" (the CLI cuts an unquoted one at the first space); its closing quote belongs to the fragment. */
  function atFragment() {
    const caret = input.selectionStart != null ? input.selectionStart : input.value.length;
    const m = /(?:^|\s)@(?:"([^"\n]*)|([^\s@"]*))$/.exec(input.value.slice(0, caret));
    if (!m) return null;
    const quoted = m[1] != null;
    const query = quoted ? m[1] : m[2];
    if (query.startsWith("browser:")) return null;
    return {
      start: caret - query.length - (quoted ? 2 : 1),
      end: quoted && input.value[caret] === '"' ? caret + 1 : caret,
      query,
    };
  }

  /** Inserts text at the caret and re-runs the input pipeline (focus + autocomplete). */
  function insertAtCaret(text) {
    const start = input.selectionStart != null ? input.selectionStart : input.value.length;
    const end = input.selectionEnd != null ? input.selectionEnd : start;
    const before = input.value.slice(0, start);
    // "@" needs a word boundary in front to register as a mention
    if (text[0] === "@" && before.length > 0 && !/\s$/.test(before)) text = " " + text;
    input.value = before + text + input.value.slice(end);
    const caret = before.length + text.length;
    input.focus();
    input.setSelectionRange(caret, caret);
    input.dispatchEvent(new Event("input"));
  }

  function maybeOpenAtAutocomplete() {
    const frag = atFragment();
    if (!frag) { closeAtAutocomplete(); return; }
    if (atSession && frag.query === atQuery) { atCaret = input.selectionStart; return; }
    atSession = true;
    atQuery = frag.query;
    atStale = true;
    atPickWhenFresh = false;
    atCaret = input.selectionStart;
    post("files.search", { id: ++atSeq, query: frag.query }); // the host ranks the whole workspace; the old list stays until then
  }

  function onFileMatches(m) {
    if (!atSession || m.id !== atSeq) return; // typed on, picked or closed meanwhile
    atStale = false;
    if (!atFragment()) { closeAtAutocomplete(); return; }
    const files = (m.files || []).slice(0, 30);
    const pick = atPickWhenFresh;
    atPickWhenFresh = false;
    if (!files.length) { hideAtList(); return; }
    openAtAutocomplete(files);
    if (pick) selectAtAutocomplete(0);
  }

  function openAtAutocomplete(matches) {
    atAutoItems = matches;
    atAutoIndex = 0;
    if (!atAutoEl) {
      atAutoEl = el("div", "popover autocomplete file-autocomplete");
      overlayLayer.appendChild(atAutoEl);
    }
    atAutoEl.innerHTML = "";
    matches.forEach((f, idx) => {
      const slash = f.path.lastIndexOf("/");
      const name = slash === -1 ? f.path : f.path.slice(slash + 1);
      const dir = slash === -1 ? "" : f.path.slice(0, slash);
      const b = el("button", "menu-item" + (idx === 0 ? " active" : ""));
      b.appendChild(f.isDir ? iconFolder() : iconFile());
      b.appendChild(el("span", "fa-name", name + (f.isDir ? "/" : "")));
      b.appendChild(el("span", "mi-sub", dir));
      b.addEventListener("mousedown", (e) => { e.preventDefault(); selectAtAutocomplete(idx); });
      atAutoEl.appendChild(b);
    });
    atAutoOpen = true;
    atCaret = input.selectionStart;
    positionPopover(composer, atAutoEl, { align: "start", side: "top" });
  }

  function hideAtList() {
    if (atAutoEl) { atAutoEl.remove(); atAutoEl = null; }
    atAutoOpen = false;
    atAutoItems = [];
  }
  function closeAtAutocomplete() {
    hideAtList();
    atSession = false;
    atQuery = null;
    atPickWhenFresh = false;
  }

  // the caret moved without typing (arrow keys, Home, a click) → the open list follows it or closes
  function syncAtCaret() {
    if (atAutoOpen && input.selectionStart !== atCaret) maybeOpenAtAutocomplete();
  }
  input.addEventListener("keyup", syncAtCaret);
  input.addEventListener("click", syncAtCaret);

  function selectAtAutocomplete(idx) {
    const f = atAutoItems[idx];
    const frag = atFragment();
    if (!f || !frag) { closeAtAutocomplete(); return; }
    const quoted = /\s/.test(f.path);
    const path = f.path + (f.isDir ? "/" : "");
    const insertion = (quoted ? '@"' + path + '"' : "@" + path) + (f.isDir ? "" : " ");
    input.value = input.value.slice(0, frag.start) + insertion + input.value.slice(frag.end);
    // a folder keeps the caret inside the quotes, so the next level can be picked or typed
    const newCaret = frag.start + insertion.length - (quoted && f.isDir ? 1 : 0);
    input.focus();
    input.setSelectionRange(newCaret, newCaret);
    closeAtAutocomplete();
    input.dispatchEvent(new Event("input")); // folders re-open the list for drilling down
  }

  function handleAtAutocompleteKey(e) {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      atAutoIndex = (atAutoIndex + 1) % atAutoItems.length;
      refreshAtAutoActive(); return true;
    }
    if (e.key === "ArrowUp") {
      e.preventDefault();
      atAutoIndex = (atAutoIndex - 1 + atAutoItems.length) % atAutoItems.length;
      refreshAtAutoActive(); return true;
    }
    if (e.key === "Enter" || e.key === "Tab") {
      e.preventDefault();
      if (atStale) atPickWhenFresh = true; // the list on screen is not the one for this text
      else selectAtAutocomplete(atAutoIndex);
      return true;
    }
    if (e.key === "Escape") {
      e.preventDefault();
      closeAtAutocomplete(); return true;
    }
    return false;
  }
  function refreshAtAutoActive() {
    if (!atAutoEl) return;
    const items = atAutoEl.querySelectorAll(".menu-item");
    items.forEach((it, i) => it.classList.toggle("active", i === atAutoIndex));
    if (items[atAutoIndex]) items[atAutoIndex].scrollIntoView({ block: "nearest" });
  }

  function iconFile() {
    return svg('<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><path d="M14 2v6h6"/>', { width: 14, height: 14, "stroke-width": 1.6 });
  }
  function iconFolder() {
    return svg('<path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/>', { width: 14, height: 14, "stroke-width": 1.6 });
  }
  function iconImage() {
    return svg('<rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><path d="M21 15l-5-5L5 21"/>', { width: 14, height: 14, "stroke-width": 1.6 });
  }

  // A small "?" badge that shows an option's description as a hover tooltip, so a popover stays
  // compact instead of carrying a full description line under every option. Module scope — the
  // Model·Mode popover and the gear popover both use it.
  function helpBadge(desc) {
    const b = el("span", "mm-help", "?");
    b.title = desc;
    b.setAttribute("aria-label", desc);
    b.addEventListener("click", (e) => e.stopPropagation()); // clicking the badge must not toggle/select the row
    return b;
  }

  // -------------------------------------------------------------------------
  // Model·Mode popover
  // -------------------------------------------------------------------------
  modelModeBtn.addEventListener("click", function () {
    const pop = el("div", "popover mm-pop");

    // Model — newest model per family at the top level, older generations in a submenu
    const s1 = el("div", "mm-section");
    s1.appendChild(el("div", "mm-section-title", "Model"));
    let submenuToggle = null;   // the "More models" row (set below when there are older models)
    let submenuIds = [];        // ids that live in the flyout → drive the toggle's own radio dot
    const selectModel = (md, row) => {
      state.model = md.id;
      s1.querySelectorAll(".radio-row").forEach((r) => r.classList.remove("selected"));
      if (modelFlyout) modelFlyout.querySelectorAll(".radio-row").forEach((r) => r.classList.remove("selected"));
      row.classList.add("selected");
      if (submenuToggle) submenuToggle.classList.toggle("selected", submenuIds.indexOf(md.id) >= 0);
      updateModelModeLabel();
      post("model.set", { model: md.id });
    };
    const modelRow = (md) => {
      const row = el("div", "radio-row" + (state.model === md.id ? " selected" : ""));
      row.appendChild(el("span", "radio-dot"));
      row.appendChild(el("span", null, md.label));
      row.addEventListener("click", () => selectModel(md, row));
      return row;
    };

    const primary = MODELS.filter((m) => m.primary !== false);
    const older = MODELS.filter((m) => m.primary === false);
    // A session can carry a model that is no longer offered (older chat, CLI downgrade): keep it
    // visible and selected instead of silently showing an unselected list.
    if (state.model && !MODELS.some((m) => m.id === state.model))
      s1.appendChild(modelRow({ id: state.model, label: state.model }));
    primary.forEach((md) => s1.appendChild(modelRow(md)));

    if (older.length) {
      // "More models" opens a flyout to the LEFT of the picker — a separate element next to the
      // popover, so the picker itself never changes size. Its own radio dot mirrors the submenu:
      // lit whenever the active model lives in there.
      const toggle = el("div", "radio-row mm-submenu-toggle");
      toggle.appendChild(el("span", "radio-dot"));
      toggle.appendChild(el("span", null, "More models"));
      toggle.appendChild(el("span", "mm-submenu-caret", "‹"));
      toggle.classList.toggle("selected", older.some((m) => m.id === state.model));
      submenuToggle = toggle;
      submenuIds = older.map((m) => m.id);
      const openFlyout = () => openModelFlyout(pop, toggle, older, modelRow);
      toggle.addEventListener("mouseenter", openFlyout);
      toggle.addEventListener("mouseleave", scheduleModelFlyoutClose);
      toggle.addEventListener("click", () => {
        if (modelFlyout) closeModelFlyout();
        else openFlyout();
      });
      s1.appendChild(toggle);
    }
    pop.appendChild(s1);

    // Effort — the CLI's --effort levels (claude 2.1.x)
    const s2 = el("div", "mm-section");
    s2.appendChild(el("div", "mm-section-title", "Effort / Thinking"));
    const segE = el("div", "seg-effort segmented");
    const EFFORT_LEVELS = [
      ["low", "Low"],
      ["medium", "Med"],
      ["high", "High"],
      ["xhigh", "XHigh"],
      ["max", "Max"],
    ];
    EFFORT_LEVELS.forEach(([lvl, label]) => {
      // "max" gets a marker class so the segment (and the bottom pill) can play a special looping effect.
      const b = el("button", "seg-btn" + (lvl === "max" ? " seg-effort-max" : "") + (state.effort === lvl ? " active" : ""), label);
      b.title = lvl;
      b.addEventListener("click", () => {
        state.effort = lvl;
        segE.querySelectorAll(".seg-btn").forEach((x) => x.classList.remove("active"));
        b.classList.add("active");
        updateModelModeLabel();   // refresh the bottom pill so Max's effect turns on/off immediately
        post("effort.set", { effort: lvl });
      });
      segE.appendChild(b);
    });
    s2.appendChild(segE);
    pop.appendChild(s2);

    // NOTE: no separate Plan-Mode toggle — "Plan" in the Permission radio below is
    // the same thing (--permission-mode plan); one source of truth.

    // Ultracode — injects the "ultracode" keyword into each prompt (multi-agent
    // orchestration in the CLI). Not an effort level, hence its own toggle.
    const s3 = el("div", "mm-section");
    s3.appendChild(el("div", "mm-section-title", "Ultracode"));
    const ultraRow = el("div", "toggle-row ultra-row" + (state.ultracode ? " on" : ""));
    const ultraLabel = el("span", "label", "Ultracode");
    ultraLabel.appendChild(helpBadge("Multi-agent orchestration — spawns subagent workflows, uses far more tokens."));
    ultraRow.appendChild(ultraLabel);
    ultraRow.appendChild(el("span", "toggle-switch"));
    ultraRow.addEventListener("click", () => {
      state.ultracode = !state.ultracode;
      ultraRow.classList.toggle("on", state.ultracode);
      updateModelModeLabel();
      post("ultracode.set", { enabled: state.ultracode });
    });
    s3.appendChild(ultraRow);
    pop.appendChild(s3);

    // Permission radio — each mode's sub-toggle (if any) is nested directly beneath its radio
    // and shown only while that mode is selected.
    const s4 = el("div", "mm-section");
    s4.appendChild(el("div", "mm-section-title", "Permission"));

    // "Auto-accept commands" (under Auto-accept edits) — also run Bash/PowerShell/MCP without a
    // prompt (questions still ask). "Review edits in the editor" (under Ask) — file edits open
    // inline in the code editor with per-hunk Accept/Reject instead of the chat diff card.
    function buildSubToggle(stateKey, msgType, label, hint) {
      const wrap = el("div", "mm-subtoggle");
      const row = el("div", "toggle-row" + (state[stateKey] ? " on" : ""));
      const lbl = el("span", "label", label);
      lbl.appendChild(helpBadge(hint));
      row.appendChild(lbl);
      row.appendChild(el("span", "toggle-switch"));
      wrap.appendChild(row);
      // the sub-toggle block toggles on click (the "?" badge shows the description on hover)
      wrap.addEventListener("click", (e) => {
        e.stopPropagation(); // don't bubble to the mode radio it's nested inside
        state[stateKey] = !state[stateKey];
        row.classList.toggle("on", state[stateKey]);
        post(msgType, { enabled: state[stateKey] });
      });
      return wrap;
    }
    // mode → its nested sub-toggle element(s) (modes without one stay bare)
    const subToggles = {
      acceptEdits: [
        buildSubToggle("autoAcceptCommands", "autoAcceptCommands.set", "Auto-accept commands",
          "In Auto-accept edits, also run Bash, PowerShell and MCP tools without asking. Questions still prompt."),
        buildSubToggle("reviewEditsAtTurnEnd", "reviewEditsAtTurnEnd.set", "Review all edits at end of turn",
          "Edits still apply live; at the end of each turn the changed files are listed above the composer. " +
          "Open one to review it with per-hunk Accept/Reject (rejecting reverts the change). The next prompt " +
          "is blocked until every file is reviewed or you choose Keep all."),
      ],
      ask: [
        buildSubToggle("reviewEditsInEditor", "reviewEditsInEditor.set", "Review edits in the editor",
          "Open file edits in the code editor with an inline red/green diff and per-hunk Accept/Reject."),
      ],
    };

    if (!hasEditor) { // both reviews happen in the code editor
      subToggles.acceptEdits.pop();
      delete subToggles.ask;
    }

    const perms = [
      ["ask", "Ask before edits", "Claude asks for your approval before each file edit and command."],
      ["acceptEdits", "Auto-accept edits", "File edits apply automatically; commands and questions still ask."],
      ["plan", "Plan", "Claude only researches and proposes a plan — no edits or commands until you approve it."],
      ["bypass", "Bypass", "Everything runs without asking. Use only in a trusted workspace."],
    ];
    perms.forEach(([mode, label, desc]) => {
      const row = el("div", "radio-row" + (state.permissionMode === mode ? " selected" : ""));
      row.appendChild(el("span", "radio-dot"));
      const text = el("div", "radio-text");
      const radioLabel = el("span", "radio-label", label);
      radioLabel.appendChild(helpBadge(desc));
      text.appendChild(radioLabel);
      // nest the mode's sub-toggle INSIDE its text column so it reads as a child of the
      // mode (indented under the label, shown only while that mode is selected)
      if (subToggles[mode]) subToggles[mode].forEach((t) => text.appendChild(t));
      row.appendChild(text);
      const applyMode = () => {
        state.permissionMode = mode;
        s4.querySelectorAll(".radio-row").forEach((r) => r.classList.remove("selected"));
        row.classList.add("selected");
        updateModelModeLabel();
        post("permission.set", { mode });
        syncSubToggles();
        // the sub-toggles just showed/hid → the popover's height changed; re-anchor it to the
        // button (a "top" popover otherwise floats when it shrinks, or runs off-screen when it grows).
        if (openOverlay && openOverlay.reposition) openOverlay.reposition();
      };
      row.addEventListener("click", () => {
        // Bypass runs every edit/command without asking — warn before enabling it (only when
        // switching in; re-selecting the active mode needs no confirmation). Cancel leaves the
        // current mode untouched.
        if (mode === "bypass" && state.permissionMode !== "bypass") {
          openConfirmModal({
            title: "Switch to Bypass mode?",
            message: "In Bypass mode Claude applies every file edit and runs every command " +
              "without asking. It can make unwanted changes or run commands you didn't intend. " +
              "Only use it in a workspace you trust.",
            confirmLabel: "Enable Bypass",
            danger: true,
            onConfirm: applyMode,
          });
          return;
        }
        applyMode();
      });
      s4.appendChild(row);
    });

    // show only the selected mode's sub-toggle
    function syncSubToggles() {
      for (const mode in subToggles)
        subToggles[mode].forEach((t) => {
          t.style.display = state.permissionMode === mode ? "" : "none";
        });
    }
    syncSubToggles();

    pop.appendChild(s4);

    openPopover(this, pop, { align: "end", side: "top", grow: true });
  });

  // -------------------------------------------------------------------------
  // Relative time
  // -------------------------------------------------------------------------
  function relativeTime(iso) {
    if (!iso) return "";
    const then = new Date(iso).getTime();
    if (isNaN(then)) return "";
    const diff = Date.now() - then;
    const min = Math.floor(diff / 60000);
    if (min < 1) return "just now";
    if (min < 60) return min + "m ago";
    const hr = Math.floor(min / 60);
    if (hr < 24) return hr + "h ago";
    const d = Math.floor(hr / 24);
    if (d < 7) return d + "d ago";
    return new Date(then).toLocaleDateString();
  }

  // -------------------------------------------------------------------------
  // ResizeObserver on root (debounced ~50ms, rAF-batched)
  // -------------------------------------------------------------------------
  let resizeTimer = null;
  let rafPending = false;
  const ro = new ResizeObserver(() => {
    if (resizeTimer) clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => {
      if (rafPending) return;
      rafPending = true;
      requestAnimationFrame(() => {
        rafPending = false;
        recomputeMaxInputHeight();
        applyHeightClass();
        measureHeader();
        renderTabStrip(); // more or fewer chats fit
        if (openOverlay) openOverlay.reposition();
      });
    }, 50);
  });
  ro.observe(root);

  function applyHeightClass() {
    root.classList.toggle("h-short", root.clientHeight < 180);
  }

  // -------------------------------------------------------------------------
  // Mock adapter (§2.6) — simulate host when no WebView bridge
  // -------------------------------------------------------------------------
  let mock = null;
  if (!hasHost) {
    // one simulated session per chat in the strip, plus the places the host would keep (strip, history, archive)
    const mocks = {};
    const ago = (days) => new Date(Date.now() - days * 86400000).toISOString();
    const chat = (id, title, days, preview) => ({ id, title, updatedAt: ago(days), preview });
    const mockStrip = [
      { id: "t1", chat: { id: "mock-1", title: "Untitled", updatedAt: ago(0), preview: "" } },
      { id: "t2", chat: chat("mock-2", "Fix diff renderer", 0.1, "The inline diff was off by one line") },
      { id: "t3", chat: chat("mock-3", "Add status bar meters", 1, "Session and weekly usage") },
      { id: "t4", chat: chat("mock-4", "Round invoice totals", 2, "Totals differ by a cent when discounts apply") },
    ];
    const mockHistory = [
      chat("mock-5", "Refactor the parser module", 3, "Split the parser into a reader and a mapper"),
      chat("mock-6", "Cart badge is not updated", 4, "The badge listens to the wrong event"),
      chat("mock-7", "Export orders as CSV", 6, "Semicolons for Excel, UTF-8 with BOM"),
    ];
    const mockArchive = [
      chat("mock-8", "Database migration for customers", 12, "Adds an index on the email column"),
      chat("mock-9", "Slow product search", 21, "The query ran once per category"),
      chat("mock-10", "Login page redesign", 40, "Two columns, the form on the right"),
    ];
    let mockActive = "t1", mockNextTab = 5;
    const mockFor = (id) => mocks[id] || (mocks[id] = createMock(id));
    const place = (id) => mockStrip.findIndex((x) => x.id === id);
    const byDate = (a, b) => (a.updatedAt < b.updatedAt ? 1 : -1);
    const later = (m, ms) => setTimeout(() => handle(m), ms || 0);
    const mockTabsState = () => later({ type: "tabs.state", tabs: mockStrip.map((x) => ({ id: x.id })), activeId: mockActive });
    const mockLists = () => {
      const known = mockStrip.filter((x) => x.chat.preview).map((x) => x.chat).concat(mockHistory).sort(byDate);
      later({ type: "session.list", sessions: known, archived: mockArchive.length }, 40);
      later({ type: "archive.list", sessions: mockArchive.slice().sort(byDate) }, 40);
    };
    const mockTake = (list, id) => { const i = list.findIndex((x) => x.id === id); return i < 0 ? null : list.splice(i, 1)[0]; };
    const mockInsert = (c) => {
      const id = "t" + mockNextTab++;
      mockStrip.unshift({ id, chat: c || { id: "mock-new-" + id, title: "Untitled", updatedAt: ago(0), preview: "" } });
      mockActive = id;
      while (mockStrip.length > 10) mockHistory.push(mockStrip.pop().chat);
      mockTabsState();
      setTimeout(() => mockFor(id).receive(c ? { type: "mock.show", chat: c } : { type: "session.new", tab: id }), 0);
      mockLists();
    };
    const mockLeave = (id, list) => {
      const i = place(id);
      if (i < 0) return;
      const left = mockStrip.splice(i, 1)[0];
      if (mocks[id]) mocks[id].dispose();
      delete mocks[id];
      if (left.chat.preview) list.push(left.chat);
      if (!mockStrip.length) return mockInsert(null);
      if (mockActive === id) mockActive = mockStrip[Math.min(i, mockStrip.length - 1)].id;
      mockShow(mockActive);
      mockTabsState();
      mockLists();
    };
    const mockShow = (id) => {
      const x = mockStrip[place(id)];
      if (x && x.chat.preview && !x.shown) { x.shown = true; mockFor(id).receive({ type: "mock.show", chat: x.chat }); }
    };
    const mockMatches = (type, list, query) => later({ type, query,
      hits: list.slice(0, 1).map((s) => ({ id: s.id, snippet: "… the " + query + " is read line by line …" })) }, 60);
    mock = {
      receive(msg) {
        switch (msg.type) {
          case "ready":
            mockTabsState();
            mockFor("t1").receive(msg);
            mockStrip.slice(1).forEach((x) => setTimeout(() => mockFor(x.id).receive({ type: "mock.frame", chat: x.chat }), 25));
            return;
          case "tab.select":
            mockActive = msg.id;
            return mockShow(msg.id);
          case "tab.draft": return;
          case "chat.new": {
            const unused = mockStrip.find((x) => !x.chat.preview && !hasDraft(tabById(x.id)) && !tabById(x.id).messages.length);
            if (!unused) return mockInsert(null);
            mockStrip.splice(mockStrip.indexOf(unused), 1);
            mockStrip.unshift(unused);
            mockActive = unused.id;
            return mockTabsState();
          }
          case "chat.move": {
            const moved = mockStrip.splice(place(msg.id), 1)[0];
            const at = msg.before ? place(msg.before) : -1;
            mockStrip.splice(at < 0 ? mockStrip.length : at, 0, moved);
            return mockTabsState();
          }
          case "chat.toHistory": return mockLeave(msg.id, mockHistory);
          case "chat.archive": {
            if (msg.id) return mockLeave(msg.id, mockArchive);
            const c = mockTake(mockHistory, msg.sessionId);
            if (c) mockArchive.push(c);
            else mockStrip.filter((x) => x.chat.id === msg.sessionId).forEach((x) => mockLeave(x.id, mockArchive));
            return mockLists();
          }
          case "session.load": {
            const x = mockStrip.find((y) => y.chat.id === msg.sessionId);
            if (!x) return mockInsert(mockTake(mockHistory, msg.sessionId) || mockTake(mockArchive, msg.sessionId));
            mockStrip.splice(mockStrip.indexOf(x), 1);
            mockStrip.unshift(x);
            mockActive = x.id;
            mockShow(x.id);
            return mockTabsState();
          }
          case "session.listRequest":
          case "archive.listRequest": return mockLists();
          case "session.search": return mockMatches("session.matches", mockHistory, msg.query);
          case "archive.search": return mockMatches("archive.matches", mockArchive, msg.query);
          case "archive.delete": mockTake(mockArchive, msg.sessionId); return mockLists();
          case "session.rename": mockStrip.forEach((x) => { if (x.id === msg.tab) x.chat.title = msg.title; }); return;
          case "prompt.send": {
            const x = mockStrip[place(msg.tab || mockActive)];
            if (x) Object.assign(x.chat, { preview: msg.text || "…", updatedAt: ago(0), title: x.chat.title === "Untitled" ? (msg.text || "").slice(0, 48) : x.chat.title });
            break; // the chat's own mock answers
          }
        }
        const id = msg.tab && !isPanelMessage(msg.type) && place(msg.tab) >= 0 ? msg.tab : mockActive;
        return mockFor(id).receive(msg);
      },
    };
    // Browser-only hook to stage exact UI states (e.g. for README screenshots): inject host→web messages
    // directly, bypassing the mock's timeline. Never present inside Visual Studio (hasHost).
    window.astrogatorMock = { send: (m) => handle(m) };
  }

  /** The mock's way into the dispatcher (createMock shadows `handle` to tag its messages with the tab). */
  function handleFromMock(m) { return handle(m); }

  function createMock(tabId) {
    let mockBackground = [];
    const handle = (m) => {
      const result = handleFromMock(m.tab ? m : Object.assign({ tab: tabId }, m));
      // remote control armed during a turn starts once the turn is over (the host does it on TurnReleased)
      if (m.type === "status" && m.state === "ready" && mockRemotePending) {
        mockRemotePending = false;
        setTimeout(onRemoteStart, 50);
      }
      return result;
    };
    let idc = 0;
    const nid = (p) => p + "-" + (++idc);
    let stopped = false;
    let timers = [];
    const sched = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
    const clearTimers = () => { timers.forEach(clearTimeout); timers = []; };

    function darkOrLight() {
      return (window.matchMedia && window.matchMedia("(prefers-color-scheme: light)").matches) ? "light" : "dark";
    }

    const answerMd =
      "Here's a quick plan and a small example.\n\n" +
      "**Steps:**\n" +
      "- Parse the `stream-json` events\n" +
      "- Map them to *domain events*\n" +
      "- Render incrementally\n\n" +
      "See [the docs](https://example.com/docs) for details. Inline `code` looks like this.\n\n" +
      "```js\n" +
      "// stream parser\n" +
      "function parse(line) {\n" +
      "  const ev = JSON.parse(line);\n" +
      "  if (ev.type === \"text_delta\") {\n" +
      "    return { kind: \"delta\", text: ev.text };\n" +
      "  }\n" +
      "  return null;\n" +
      "}\n" +
      "```\n\n" +
      "That should get you started.";

    // "Plugins, skills & MCP" panel — fictional data (SampleShop), shaped like the host's answers
    function mockManageLoad(tab) {
      const now = Date.now();
      const iso = (days) => new Date(now - days * 86400000).toISOString();
      switch (tab) {
        case "installed":
          return sendIn("manage.plugins", { installed: [
            { id: "commit-commands@claude-plugins-official", name: "commit-commands", marketplace: "claude-plugins-official", version: "1.0.1",
              scope: "user", enabled: true, installedAt: iso(12), lastUpdated: iso(2), errors: [] },
            { id: "shop-conventions@sampleshop-tools", name: "shop-conventions", marketplace: "sampleshop-tools", version: "0.4.0",
              scope: "project", enabled: true, projectEnabled: true, projectPath: "C:\\src\\SampleShop", installedAt: iso(30), errors: [] },
            { id: "legacy-linter@sampleshop-tools", name: "legacy-linter", marketplace: "sampleshop-tools", version: "2f9c1e07ab33",
              scope: "user", enabled: false, installedAt: iso(90), errors: ["skills/check/SKILL.md: missing description"] },
            { id: "team-notes@synced", name: "team-notes", marketplace: "synced", version: "1.2.0", scope: "synced", enabled: true, errors: [] },
          ] }, 400);
        case "discover":
          return sendIn("manage.available", {
            plugins: [
              { id: "code-review@claude-plugins-official", name: "code-review", marketplace: "claude-plugins-official", installCount: 477558,
                description: "Automated code review for pull requests with several specialised agents." },
              { id: "feature-dev@claude-plugins-official", name: "feature-dev", marketplace: "claude-plugins-official", installCount: 269187,
                description: "A guided feature workflow: explore the code, design the change, implement and review it." },
              { id: "commit-commands@claude-plugins-official", name: "commit-commands", marketplace: "claude-plugins-official", installCount: 178476,
                description: "Commands for git commit workflows including commit, push, and PR creation." },
              { id: "shop-conventions@sampleshop-tools", name: "shop-conventions", marketplace: "sampleshop-tools", installCount: 42,
                description: "SampleShop's naming rules, folder layout and review checklist as skills." },
              { id: "invoice-pdf@sampleshop-tools", name: "invoice-pdf", marketplace: "sampleshop-tools",
                description: "Generates and checks SampleShop invoice PDFs." },
            ],
            installedIds: ["commit-commands@claude-plugins-official", "shop-conventions@sampleshop-tools"],
          }, 700);
        case "skills":
          return sendIn("manage.skills", {
            skills: [
              { name: "release-notes", source: "personal", description: "Writes release notes from the changelog and merged PRs.",
                file: "C:\\Users\\dev\\.claude\\skills\\release-notes\\SKILL.md", state: "on", loaded: true, canOverride: true, canEdit: true },
              { name: "old-deploy", source: "personal", description: "The deploy steps before the CI move.",
                file: "C:\\Users\\dev\\.claude\\skills\\old-deploy\\SKILL.md", state: "off", stateScope: "local", loaded: false, canOverride: true, canEdit: true },
              { name: "cart-totals", source: "project", description: "How SampleShop computes cart totals, taxes and discounts.",
                file: "C:\\src\\SampleShop\\.claude\\skills\\cart-totals\\SKILL.md", state: "user-invocable-only", stateScope: "local", loaded: true, canOverride: true, canEdit: true },
              { name: "commit-commands:commit", source: "plugin", pluginId: "commit-commands@claude-plugins-official", description: "Create a git commit.",
                file: "C:\\Users\\dev\\.claude\\plugins\\cache\\claude-plugins-official\\commit-commands\\1.0.1\\skills\\commit\\SKILL.md", state: "on", loaded: true, canOverride: false, canEdit: false },
              { name: "doctor", source: "bundled", state: "on", loaded: true, canOverride: true, canEdit: false },
            ],
            bundledDisabled: false, bundledScope: null, loadedKnown: true, hasWorkspace: true,
          }, 400);
        case "mcp":
          return sendIn("manage.mcp", { servers: [
            { name: "shop-db", scope: "local", transport: "stdio", command: "node", args: ["tools/shop-db-mcp.js", "--read-only"],
              envNames: ["SHOP_DB_URL"], headerNames: [], status: "connected", readOnly: false },
            { name: "shop-api", scope: "project", transport: "http", url: "https://api.sampleshop.example/mcp", args: [],
              envNames: [], headerNames: ["Authorization"], status: "pending", readOnly: false },
            { name: "inventory", scope: "user", transport: "stdio", command: "inventory-mcp", args: [], envNames: [], headerNames: [],
              status: "failed", detail: "CONNECTION_CLOSED: Connection closed", readOnly: false },
            { name: "plugin:shop-conventions:docs", scope: "plugin", transport: "stdio", target: "npx shop-docs-mcp@1.2.0", args: [],
              envNames: [], headerNames: [], status: "connected", readOnly: true },
          ] }, 1500);
        case "marketplaces":
          return sendIn("manage.marketplaces", { list: [
            { name: "claude-plugins-official", source: "github", origin: "anthropics/claude-plugins-official" },
            { name: "sampleshop-tools", source: "directory", origin: "C:\\src\\SampleShop\\tools\\marketplace" },
          ] }, 300);
      }
    }

    function mockPluginDetails(id) {
      if (String(id).startsWith("legacy-linter")) return null;
      return {
        description: "Commands for git commit workflows including commit, push, and PR creation",
        alwaysOnTokens: 71,
        inventory: { "Skills": ["clean_gone", "commit", "commit-push-pr"], "Agents": [], "Hooks": [], "MCP servers": [] },
        components: [{ name: "clean_gone", alwaysOn: "~50", onInvoke: "~430" }],
        raw: "",
      };
    }

    function receive(msg) {
      // web -> host (mock handles)
      switch (msg.type) {
        case "ready": return onReady();
        case "prompt.send":
          if (mockRemote) return onRemotePrompt(msg.text || "");
          if (/expired/i.test(msg.text || "")) { // the turn fails like a CLI whose login ran out
            const id = nid("a");
            sendIn("status", { state: "working" }, 0);
            sendIn("assistant.start", { id }, 150);
            sendIn("assistant.delta", { id, text: "Not logged in · Please run /login" }, 200);
            sendIn("assistant.end", { id }, 250);
            sendIn("auth.required", { message: "Not logged in · Please run /login" }, 300);
            sendIn("auth.state", mockAccount(false, "expired"), 320);
            return sendIn("status", { state: "ready" }, 350);
          }
          // the host titles a new chat after its first prompt (session.title → the tab strip)
          if (state.title === "Untitled" && msg.text) sendIn("session.title", { title: msg.text.length > 48 ? msg.text.slice(0, 48) + "…" : msg.text }, 10);
          return runTurn(msg.text);
        case "turn.stop": return onStop();
        // the host kills the command's shell → the CLI answers with a failed result (exit code 1)
        case "tool.stop":
          sendIn("tool.result", { id: msg.id, status: "error", summary: "Exit code 1" }, 150);
          return sendIn("permission.result", { requestId: msg.id, status: "failed" }, 160);
        case "background.stop":
          mockBackground = mockBackground.filter((t) => t.id !== msg.id);
          return sendIn("background.tasks", { tasks: mockBackground }, 200);
        case "session.new": return onNew();
        case "auth.login":
          sendIn("auth.login", { state: "starting", console: !!msg.console }, 0);
          return sendIn("auth.login", { state: "waiting", console: !!msg.console, hasLink: true,
            manualUrl: "https://claude.com/cai/oauth/authorize?code=true&client_id=mock&state=mock" }, 700);
        case "auth.open":
          clearTimeout(mockLoginTimer);
          mockLoginTimer = setTimeout(mockFinishLogin, 1500); // "confirmed in the browser"
          return;
        case "auth.code":
          if (/^bad/i.test(msg.code || "")) {
            return sendIn("auth.login", { state: "error", message: "That code wasn't accepted. It may be incomplete, expired, already used, or from an earlier sign-in attempt. Sign in again to get a new code." }, 600);
          }
          return mockFinishLogin();
        case "auth.cancel": clearTimeout(mockLoginTimer); return;
        case "auth.logout":
          sendIn("auth.state", mockAccount(false, "signedOut"), 400);
          return sendIn("notify", { level: "info", message: "Signed out of Claude.", autoClose: 5000 }, 420);
        case "auth.refresh": return sendIn("auth.state", mockAccount(state.loggedIn), 100);
        case "manage.load": return mockManageLoad(msg.tab);
        case "manage.action": {
          // invoice-pdf: its marketplace declares an install command — confirm it first, like the real CLI
          if (msg.action === "plugin.install" && String(msg.id).startsWith("invoice-pdf") && !msg.acceptSha256)
            return sendIn("manage.actionResult", { requestId: msg.requestId, action: msg.action, ok: false,
              message: "confirm the command", confirm: { command: "npx @sampleshop/invoice-setup --install", sha256: "ab12cd34" } }, 500);
          const reload = { "plugin.install": ["installed", "discover"], "plugin.enable": ["installed"], "plugin.disable": ["installed"],
            "plugin.update": ["installed"], "plugin.uninstall": ["installed"], "skill.state": ["skills"], "skill.bundled": ["skills"],
            "skill.create": ["skills"], "skill.delete": ["skills"], "mcp.addStdio": ["mcp"], "mcp.addRemote": ["mcp"],
            "mcp.remove": ["mcp"], "mcp.approve": ["mcp"], "marketplace.add": ["marketplaces"], "marketplace.update": ["marketplaces"],
            "marketplace.remove": ["marketplaces"] }[msg.action] || [];
          return sendIn("manage.actionResult", { requestId: msg.requestId, action: msg.action, ok: true,
            message: "(mock) " + msg.action + " done", reload }, 700);
        }
        case "manage.details": return sendIn("manage.details", { id: msg.id, details: mockPluginDetails(msg.id) }, 300);
        case "mock.frame": return sendIn("session.init", mockInit(msg.chat, true), 0);
        case "mock.show": sendIn("session.init", mockInit(msg.chat, false), 0); return onLoad(msg.chat);
        case "theme.setMode": return onThemeMode(msg.mode);
        case "accent.set": return; // applied optimistically in the UI; mock just persists nothing
        case "syntax.set": return;
        case "prompt.suggestionDismissed": return;
        case "model.set": return; // echoed into state already
        case "effort.set": return;
        case "mode.set": return;
        case "ultracode.set": return;
        case "verbosity.set": return;
        case "options.open": return sendIn("system.note", { id: nid("note"), text: "(mock) Would open the Code Astrogator settings window" }, 80);
        case "permission.set": return;
        case "autoAcceptCommands.set": return;
        case "reviewEditsInEditor.set": return;
        case "checkpoint.previewRequest":
          // Fake diff so the rewind dialog can be exercised in index.html.
          return sendIn("checkpoint.preview", {
            sha: msg.sha,
            scope: msg.scope,
            filtered: msg.scope !== "all",
            postMissing: false,
            truncated: false,
            files: msg.scope === "all"
              ? [{ path: "src/Program.cs", added: 12, removed: 3, status: "M" },
                 { path: "docs/NOTES.md", added: 4, removed: 0, status: "M" },
                 { path: "scratch.txt", added: 1, removed: 0, status: "A" }]
              : [{ path: "src/Program.cs", added: 12, removed: 3, status: "M" },
                 { path: "src/Generated.cs", added: 40, removed: 0, status: "A" }],
          }, 250);
        case "checkpoint.restore": {
          const restored = (msg.paths || []).map((p, i) => ({
            path: p, added: 12 - i, removed: 3, status: "M", action: "restored",
          }));
          const noteId = nid("rewind");
          sendIn("rewind.undoable", { id: noteId }, 340);
          sendIn("checkpoint.restored", {
            sha: msg.sha, scope: msg.scope, ok: true, noteId,
            restoredCount: restored.length, deletedCount: 0, skipped: [],
          }, 300);
          return sendIn("rewind.note", {
            id: noteId,
            text: "(mock) Rewound to checkpoint " + String(msg.sha).slice(0, 8) + " — "
              + restored.length + " file(s) restored"
              + (msg.scope === "both" ? "; conversation marked as discarded from this point." : "."),
            files: restored,
          }, 320);
        }
        case "rewind.undo":
          if (!msg.force) return sendIn("rewind.undoConfirm", { id: msg.id, files: ["src/Program.cs"] }, 150);
          sendIn("rewind.undone", { id: msg.id }, 100);
          sendIn("rewind.note", { id: nid("rewind"), text: "(mock) Rewind undone — 1 file(s) back to how they were before it.",
            files: [{ path: "src/Program.cs", added: 3, removed: 12, action: "restored" }] }, 120);
          return sendIn("rewind.undoable", { id: null }, 140);
        case "files.resolve": {
          // every C#/Markdown path "exists" in the mock workspace
          const hits = {};
          (msg.refs || []).forEach((r) => {
            const p = /^((?:src|docs)\/[^:#]+\.(?:cs|md)|OrderService\.cs)(?:(?::|#L)(\d+))?/.exec(r);
            if (p) hits[r] = { path: "C:\\Projects\\SampleShop\\" + p[1].replace(/\//g, "\\"), line: Number(p[2] || 0), column: 0 };
          });
          return sendIn("files.resolved", { id: msg.id, hits }, 60);
        }
        case "editReview.open":
          // No real editor in the mock — simulate the user accepting the edit inline.
          sendIn("system.note", { id: nid("note"), text: "(mock) Would open the file for inline review" }, 60);
          sendIn("permission.finalize", { requestId: msg.requestId, status: "approved" }, 500);
          sendIn("permission.result", { requestId: msg.requestId, status: "applied" }, 1100);
          return;
        case "permission.decision": return onDecision(msg);
        case "question.cancel": return onStop();
        case "question.answer":
          // Reproduce the host: the answer is delivered to the CLI as an MCP *deny* (answer text as
          // the message), so the tool_result comes back is_error → an errored tool.result. With the
          // race guard there is no tool card for this id, so this is a harmless no-op (no "failed"
          // card); without it the racing tool.use card below would render as failed.
          return sendIn("tool.result", { id: msg.requestId, status: "error", summary: "The user answered:\n- Framework: (see answer)" }, 40);
        case "patterns.check": // stand-in for the host's AutoApproveRisk
          return sendIn("patterns.checked", { warnings: (msg.patterns || [])
            .filter((p) => /^((bash|sh|cmd|powershell|pwsh|python|node)( [-/]\S+)* )?\*/.test(p))
            .map((p) => ({ pattern: p, text: p[0] === "*" ? "Approves every command without asking."
              : "Approves any code: \"" + p.split(" ")[0] + "\" runs whatever takes the place of the *." })) }, 20);
        case "permission.approveAlways":
          sendIn("system.note", { id: nid("note"), text: "(mock) Added auto-approve pattern" }, 40);
          return onDecision({ requestId: msg.requestId, behavior: "allow" });
        case "attach.files": return sched(() => addAttachment("Program.cs"), 150);
        case "attach.context": return sched(() => addAttachment("src/ (folder)"), 150);
        case "attach.browse": return sched(() => addAttachment("notes.md"), 150);
        case "clipboard.paste": return sched(() => addAttachment("pasted-image.png"), 150);
        case "files.search": return sendIn("files.matches", { id: msg.id, files: [
          { path: ".gitattributes", isDir: false },
          { path: ".github", isDir: true },
          { path: ".github/copilot-instructions.md", isDir: false },
          { path: ".gitignore", isDir: false },
          { path: "Assets", isDir: true },
          { path: "Assets/Bakery", isDir: true },
          { path: "Assets/Bakery/BakeryPointLight.cs", isDir: false },
          { path: "Assets/Bakery/BakeryProjectSettings.cs", isDir: false },
          { path: "src/Program.cs", isDir: false },
          { path: "docs/NOTES.md", isDir: false },
          { path: "docs/Release Notes", isDir: true },
          { path: "docs/Release Notes/Spring sale.md", isDir: false },
        ].filter((f) => f.path.toLowerCase().indexOf(String(msg.query).toLowerCase()) >= 0) }, 40);
        // Mock preview payloads so the inline image/text previews (and the image lightbox) can be
        // exercised in index.html. The image is a generated SVG — zooming it shows crisp edges, which
        // makes it obvious whether the lightbox transform is applied.
        case "attachment.preview": {
          const isImg = /\.(png|jpe?g|gif|bmp|webp|svg|ico|apng|avif)$/i.test(String(msg.path || ""));
          if (isImg) {
            // "phone" in the name → a portrait phone screenshot (exercises the side-by-side attachment rows)
            const [w, h] = /phone/i.test(String(msg.path)) ? [400, 780] : [640, 400];
            const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="' + w + '" height="' + h + '">' +
              '<defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1">' +
              '<stop offset="0" stop-color="#8d5fc7"/><stop offset="1" stop-color="#2b6cb0"/></linearGradient></defs>' +
              '<rect width="' + w + '" height="' + h + '" fill="url(#g)"/>' +
              '<circle cx="200" cy="150" r="70" fill="none" stroke="#fff" stroke-width="6"/>' +
              '<text x="' + w / 2 + '" y="' + (h - 40) + '" fill="#fff" font-family="sans-serif" font-size="28" text-anchor="middle">' +
              'mock preview ' + w + 'x' + h + '</text></svg>'; // ASCII only: btoa() of "×" is no valid UTF-8 → broken SVG
            return sendIn("attachment.preview", { token: msg.token, ok: true, kind: "image",
              dataUri: "data:image/svg+xml;base64," + btoa(svg) }, 200);
          }
          return sendIn("attachment.preview", { token: msg.token, ok: true, kind: "text",
            text: "// mock preview of " + msg.path + "\nline 1\nline 2\nline 3\n", truncated: true }, 200);
        }
        case "slash.run": return onSlash(msg.command);
        case "editor.insert": return;
        // Mock: exercise the notification stack (real host opens the file / reveals the folder).
        case "editor.openFile":
          return sendIn("notify", { level: "error", autoClose: 10000,
            message: "File not found: " + (msg.path || "(unknown)") }, 60);
        // context popover → autocompact window (real host: ~/.claude/settings.json)
        case "autocompact.get":
        case "autocompact.set": {
          if (msg.type === "autocompact.set") mockAutoCompact = msg.value === "auto" ? null : Number(msg.value);
          return sendIn("autocompact.state", { model: String(msg.model || "").replace(/\[.*$/, ""),
            userWindow: mockAutoCompact, perModel: false, overrideScope: null, overrideWindow: null, envSet: false,
            file: "~/.claude/settings.json" }, 80);
        }
        case "path.open": // show_path / show_image buttons (real host: default program / Explorer)
          return sendIn("notify", { level: "info", autoClose: 4000,
            message: (msg.reveal ? "Would show in Explorer: " : "Would open: ") + (msg.path || "(unknown)") }, 60);
        case "remote.start":
          if (state.status === "working" || state.status === "waiting-permission") {
            mockRemotePending = true;
            return sendIn("remote.state", { state: "pending", message: "Remote control starts as soon as Claude has finished this turn." }, 50);
          }
          return onRemoteStart();
        case "remote.stop":
          if (mockRemotePending) { mockRemotePending = false; return sendIn("remote.state", { state: "stopped" }, 50); }
          return onRemoteStop();
        case "activeFile.setEnabled":
          mockActiveFileEnabled = !!msg.enabled; // session-only in the mock too
          return sendIn("activeFile", { name: "OrderService.cs", path: "C:/src/SampleShop/Services/OrderService.cs", optionEnabled: true, enabled: mockActiveFileEnabled, lines: "42-58" }, 60);
        case "activeFile.refresh": return; // mock keeps a static selection
      }
    }

    let mockActiveFileEnabled = true;

    // ── remote control mock — a CLI background session: banner, link + QR after "connecting",
    //    then the "phone" works (busy) and goes idle again ──
    let mockRemote = false;
    let mockAutoCompact = 600000;  // the mock's autoCompactWindow (null = auto)
    let mockRemotePending = false; // armed during a turn — starts at the turn's "ready" (see the status hook below)
    let mockMirror = null; // what the "remote transcript" holds (null = the page shows the local record)
    // a prompt from the panel during Remote Control: "typed into the session", then mirrored back incrementally
    function onRemotePrompt(text) {
      sendIn("remote.prompt", { state: "sending" }, 0);
      sched(() => {
        if (!mockRemote) return;
        handle({ type: "remote.prompt", tab: tabId, state: "sent" });
        const reset = !mockMirror;
        if (reset) mockMirror = [{ role: "user", id: "rm-0", text: "Earlier prompt from the phone", ts: new Date().toISOString() },
          { role: "assistant", id: "rm-1", text: "Earlier answer, mirrored from the remote transcript.", ts: new Date().toISOString() }];
        const from = reset ? 0 : mockMirror.length;
        mockMirror.push({ role: "user", id: nid("rm"), text, ts: new Date().toISOString() });
        handle({ type: "transcript.mirror", tab: tabId, reset, from, messages: mockMirror.slice(from) });
        sched(() => {
          if (!mockRemote) return;
          const at = mockMirror.length;
          mockMirror.push({ role: "assistant", id: nid("rm"), text: "(mock) Done in the remote session — the panel only redraws this new message.", ts: new Date().toISOString() });
          handle({ type: "transcript.mirror", tab: tabId, reset: false, from: at, messages: mockMirror.slice(at) });
        }, 1800);
      }, 1200);
    }
    function onRemoteStart() {
      mockRemote = true;
      const url = "https://claude.ai/code/session_01AstrogatorDemoSession" + (tabId === "t1" ? "42" : "-" + tabId);
      const base = { tab: tabId, inTerminal: false, canOpenTerminal: true, canPrompt: true };
      mockMirror = null;
      sendIn("remote.state", Object.assign({ state: "starting" }, base), 100);
      sendIn("remote.state", Object.assign({ state: "ready", message: "Connecting to Remote Control…", activity: "idle" }, base), 600);
      const live = "This chat is live for Remote Control. Scan the code or open the link in the Claude app / claude.ai/code — what happens there shows up below. \"End remote session\" returns the chat to this window.";
      sched(() => { if (mockRemote) handle(Object.assign({ type: "remote.state", state: "ready", url, message: live, activity: "idle" }, base)); }, 2200);
      sched(() => { if (mockRemote) handle(Object.assign({ type: "remote.state", state: "ready", url, message: live, activity: "busy" }, base)); }, 5000);
      sched(() => { if (mockRemote) handle(Object.assign({ type: "remote.state", state: "ready", url, message: live, activity: "idle" }, base)); }, 8000);
    }
    function onRemoteStop() {
      const wasActive = mockRemote;
      mockRemote = false;
      sendIn("remote.state", { state: "stopped" }, 400);
      if (!wasActive) return;
      // simulate the imported remote session being loaded into the transcript
      sendIn("session.init", {
        sessionId: nid("mock-remote"), title: "Fix the login bug", model: state.model,
        effort: state.effort, planMode: false, ultracode: state.ultracode,
        permissionMode: state.permissionMode, verbosity: state.verbosity,
        cwd: state.cwd, tokens: state.tokens, limits: state.limits, plan: state.plan,
      }, 600);
      sendIn("transcript.load", {
        sessionId: "mock-remote", title: "Fix the login bug",
        messages: [
          { role: "user", id: nid("m"), text: "Fix the login bug", ts: new Date().toISOString() },
          { role: "tool", id: nid("m"), toolName: "Read", input: { file_path: "src/Auth.cs" }, status: "ok", ts: new Date().toISOString() },
          { role: "assistant", id: nid("m"), text: "Done — the token refresh now retries once before failing.", ts: new Date().toISOString() },
        ],
      }, 700);
      sendIn("system.note", { id: nid("note"), text: "Remote session imported" }, 800);
    }

    function sendIn(type, payload, ms) { sched(() => handle(Object.assign({ type, tab: tabId }, payload)), ms || 0); }

    // reset times for the meter tooltips (session in ~3h, weekly in ~4d)
    function mockLimits(sessionPct, weeklyPct) {
      return {
        sessionPct, weeklyPct,
        sessionResetsAt: new Date(Date.now() + 3 * 3600000).toISOString(),
        weeklyResetsAt: new Date(Date.now() + 4 * 86400000).toISOString(),
        sessionFetchedAt: new Date().toISOString(),
        weeklyFetchedAt: new Date().toISOString(),
      };
    }

    // fictional account (SampleShop) — the sign-in dialog is exercised with auth.login / auth.open / auth.code
    function mockAccount(loggedIn, reason) {
      return loggedIn
        ? { loggedIn: true, mode: "oauth", method: "claude.ai", provider: "firstParty", email: "dev@sampleshop.example",
            org: "SampleShop Ltd", plan: "team", canLogout: true, reason }
        : { loggedIn: false, mode: "none", method: "none", provider: "firstParty", canLogout: false, reason };
    }
    let mockLoginTimer = null;
    function mockFinishLogin() {
      sendIn("auth.login", { state: "verifying" }, 300);
      sendIn("auth.state", mockAccount(true, "signedIn"), 900);
      sendIn("auth.login", { state: "done", message: "Signed in as dev@sampleshop.example." }, 950);
    }

    function mockInit(c, transcriptFollows) {
      return { sessionId: c.id, title: c.title, transcriptFollows, model: state.model, effort: state.effort, planMode: false,
        ultracode: state.ultracode, permissionMode: state.permissionMode, cwd: "C:/src/SampleShop", tokens: 0,
        limits: mockLimits(12, 34), plan: "Team Plan" };
    }

    function onReady() {
      const resolved = darkOrLight();
      sendIn("theme", { mode: "auto", resolved, vars: {} }, 0);
      sendIn("auth.state", mockAccount(true), 10);
      sendIn("session.init", {
        sessionId: "mock-1", title: "Untitled", model: "claude-opus-5-5",
        effort: "high", planMode: false, ultracode: false, permissionMode: "ask",
        verbosity: "normal",
        cwd: "C:/src/SampleShop",
        tokens: 0, limits: mockLimits(12, 34), plan: "Team Plan",
        checkpoints: { enabled: true, gitAvailable: true, decided: true, retentionDays: 30 },
      }, 20);
      // CLI-reported slash commands (bare names, like system/init.slash_commands)
      sendIn("slash.commands", { commands: [
        "clear", "compact", "context", "init", "usage", "review", "security-review", "deep-research",
      ] }, 30);
      sendIn("activeFile", { name: "OrderService.cs", path: "C:/src/SampleShop/Services/OrderService.cs", optionEnabled: true, enabled: mockActiveFileEnabled, lines: "42-58" }, 40);
      // what the host reports from models.json for a current CLI (the static MODELS list stays conservative)
      sendIn("models.list", { models: [
        { id: "claude-opus-5-5", label: "Opus 5.5", family: "opus", primary: true },
        { id: "claude-fable-5-1", label: "Fable 5.1", family: "fable", primary: true },
        { id: "claude-sonnet-5-5", label: "Sonnet 5.5", family: "sonnet", primary: true },
        { id: "claude-haiku-5-5", label: "Haiku 5.5", family: "haiku", primary: true },
        { id: "claude-opus-5", label: "Opus 5", family: "opus", primary: false },
        { id: "claude-fable-5", label: "Fable 5", family: "fable", primary: false },
        { id: "claude-sonnet-5", label: "Sonnet 5", family: "sonnet", primary: false },
        { id: "claude-haiku-4-5", label: "Haiku 4.5", family: "haiku", primary: false },
      ] }, 45);
    }

    function onThemeMode(mode) {
      const resolved = mode === "auto" ? darkOrLight() : mode;
      sendIn("theme", { mode, resolved, vars: {} }, 0);
    }

    function onNew() {
      sendIn("session.init", {
        sessionId: nid("mock-new"), title: "Untitled", model: state.model,
        effort: state.effort, planMode: state.planMode, ultracode: state.ultracode,
        permissionMode: state.permissionMode,
        cwd: state.cwd, tokens: 0, limits: mockLimits(12, 34), plan: "Team Plan",
      }, 30);
    }

    function onLoad(s) {
      sendIn("transcript.load", {
        sessionId: s.id, title: s.title,
        messages: [
          { role: "user", id: "u1", text: "Can you explain the parser?", ts: Date.now(),
            attachments: [{ name: "NdjsonParser.cs", path: "C:/repo/Core/NdjsonParser.cs" }, { name: "OrderService.cs:42-58", path: "C:/src/SampleShop/Services/OrderService.cs#L42-58" },
              // image attachment → inline preview + clickable lightbox
              { name: "screenshot.png", path: "C:/repo/docs/screenshot.png" }] },
          { role: "assistant", id: "a1", text: "## How the parser works\n\nIt reads **NDJSON** and emits domain events — see `src/NdjsonParser.cs:42` and [the notes](docs/NOTES.md#L12).\n\n1. Read one line\n   - skip blank lines\n   - keep unknown events\n2. Map it to an event\n\n> A line is always a complete JSON object.\n\n### Events\n\n| Event | Maps to | Streamed |\n| --- | --- | :-: |\n| `text_delta` | assistant.delta | yes |\n| `tool_use` | tool.use | no |\n| `result` | turn.result | no |\n\n```json\n{ \"type\": \"text_delta\", \"text\": \"hi\" }\n```", ts: Date.now() },
        ],
      }, 100);
    }

    function onSlash(command) {
      if (command === "/clear") {
        onNew();
        return;
      }
      if (command === "/compact") {
        const pre = state.contextTokens || 26540;
        const post = Math.max(2000, Math.round(pre * 0.12));
        sendIn("status", { state: "working", text: "Compacting context…" }, 0);
        sendIn("system.note", { id: nid("n"), text: "Context compacted · " + formatNum(pre) + " → " + formatNum(post) + " tokens" }, 1400);
        sendIn("usage.update", { contextTokens: post }, 1450);
        sendIn("turn.result", { sessionId: state.sessionId, costUsd: 0.198, tokens: { input: 0, output: 0, total: 0 }, turnOutputTokens: 0, contextTokens: post, durationMs: 1500, limits: state.limits }, 1500);
        sendIn("status", { state: "ready" }, 1550);
        // fresh breakdown after the compact: the messages shrink to the summary
        const u = mockContextUsage();
        const msgs = u.categories.find((c) => c.name === "Messages");
        const free = u.categories.find((c) => c.kind === "free");
        free.tokens += msgs.tokens - 9000;
        u.totalTokens -= msgs.tokens - 9000;
        msgs.tokens = 9000;
        u.percentage = Math.round(u.totalTokens / u.maxTokens * 100);
        sendIn("context.usage", { usage: u }, 1700);
        return;
      }
      // decision #8 — slash commands answer via the result line; the host renders
      // that as a synthetic assistant block. Simulate the same here.
      const id = nid("slash");
      sendIn("status", { state: "working" }, 0);
      sendIn("assistant.start", { id }, 150);
      sendIn("assistant.delta", { id, text: "Result of `" + command + "` (mock): command executed." }, 220);
      sendIn("assistant.end", { id }, 300);
      sendIn("turn.result", { sessionId: state.sessionId, costUsd: 0.001, tokens: { input: 40, output: 12, total: state.tokens + 52 }, turnOutputTokens: 12, contextTokens: state.contextTokens + 52, durationMs: 800, limits: state.limits }, 360);
      sendIn("status", { state: "ready" }, 400);
    }

    function onStop() {
      stopped = true;
      clearTimers();
      // like the real host: the killed CLI sends no assistant.end — the "ready" status finishes the answer
      sendIn("system.note", { id: nid("n"), text: "Turn stopped" }, 0); // decision #11
      sendIn("status", { state: "ready" }, 10);
    }

    const pendingResolvers = {}; // requestId → continuation (mock permission decisions)

    let announced = false;

    function runTurn(text) {
      stopped = false;
      const aId = nid("a");
      sendIn("status", { state: "working" }, 0);
      // the host snapshots before the turn → the user bubble gets its rewind button
      sendIn("checkpoint.created", {
        messageId: nid("m"),
        sha: "mock" + Math.random().toString(16).slice(2, 10).padEnd(36, "0"),
        shortSha: "mock1234",
        createdAt: new Date().toISOString(),
      }, 30);

      // session-start note, once (host does this on the first system/init)
      if (!announced) {
        announced = true;
        sendIn("system.note", { id: nid("n"), text: "Session started · claude-opus-5-5 · C:/src/SampleShop" }, 60);
      }

      // thinking block before the answer (decision #13) — mirrors the real
      // print-mode CLI: redacted text, only a growing estimated_tokens counter
      const thId = nid("th");
      sendIn("thinking.start", { id: thId }, 120);
      let tDelay = 160;
      for (let est = 50; est <= 400; est += 50) {
        const e = est;
        sched(() => { if (!stopped) handle({ type: "thinking.delta", id: thId, text: "", estimatedTokens: e }); }, tDelay);
        tDelay += 60;
      }
      sched(() => { if (!stopped) handle({ type: "thinking.end", id: thId }); }, tDelay + 40);

      sendIn("assistant.start", { id: aId }, tDelay + 120);

      // stream ~30 chunks
      const chunks = chunkify(answerMd, 30);
      let delay = tDelay + 200;
      chunks.forEach((c) => {
        sched(() => { if (!stopped) handle({ type: "assistant.delta", id: aId, text: c }); }, delay);
        delay += 40;
      });

      // end the first assistant block (caret removed, markdown rendered)
      sched(() => { if (!stopped) handle({ type: "assistant.end", id: aId }); }, delay + 40);

      // tool use + result (long summary exercises "Show more", decision #17)
      const tId = nid("t");
      sched(() => { if (stopped) return; handle({ type: "tool.use", id: tId, name: "Read", input: { file_path: "src/Program.cs" }, status: "running" }); }, delay + 100);
      sched(() => {
        if (stopped) return;
        let longOut = "using System;\n";
        for (let i = 1; i <= 60; i++) longOut += "// line " + i + " of the file contents preview …\n";
        handle({ type: "tool.result", id: tId, status: "ok", summary: longOut });
      }, delay + 500);

      // PowerShell command with live console output (tool.output) — includes a "\r" progress bar
      // and an ANSI colour code, which the console must render like a terminal would.
      const psId = nid("ps");
      // (Mock data is deliberately generic — a fictional "SampleShop" web app, nothing from a real project.)
      sched(() => { if (stopped) return; handle({ type: "tool.use", id: psId, name: "PowerShell", status: "running", input: { command: "dotnet publish .\\src\\SampleShop.Api -c Release -o .\\publish", description: "Publish the API for the staging server", timeout: 600000 } }); }, delay + 520);
      // Grep with filters (head badges) and a short result (now shown in the body as well)
      const grepId = nid("g");
      sched(() => { if (!stopped) handle({ type: "tool.use", id: grepId, name: "Grep", status: "running", input: { pattern: "OrderService", path: "C:\\Projects\\SampleShop\\src", glob: "*.cs", "-i": true, output_mode: "files_with_matches" } }); }, delay + 525);
      sched(() => { if (!stopped) handle({ type: "tool.result", id: grepId, status: "ok", summary: "Found 2 files\nsrc\\Orders\\OrderService.cs\nsrc\\Api\\OrdersController.cs" }); }, delay + 545);
      sched(() => { if (!stopped) handle({ type: "tool.output", id: psId, text: "", start: true }); }, delay + 530); // host opens the console at task_started
      const psLines = ["Restoring packages …\n", "Building SampleShop.Api (Release) …\n", "\x1b[32mPublishing\x1b[0m\n"];
      for (let p = 0; p <= 100; p += 20) psLines.push("\r  [" + "#".repeat(p / 10) + " ".repeat(10 - p / 10) + "] " + p + "%" + (p === 100 ? "\n" : ""));
      psLines.push("SampleShop.Api -> .\\publish\\\n", "Publish succeeded.\n");
      psLines.forEach((line, i) => sched(() => { if (!stopped) handle({ type: "tool.output", id: psId, text: line }); }, delay + 560 + i * 350));
      sched(() => {
        if (stopped) return;
        handle({ type: "tool.result", id: psId, status: "ok", summary: "Restoring packages …\nBuilding SampleShop.Api (Release) …\nPublishing\n  [##########] 100%\nSampleShop.Api -> .\\publish\\\nPublish succeeded." });
      }, delay + 560 + psLines.length * 350 + 200);

      // todo checklist (decision #15)
      const todoId = nid("td");
      sched(() => {
        if (stopped) return;
        handle({
          type: "tool.use", id: todoId, name: "TodoWrite", status: "running",
          input: { todos: [
            { content: "Parse NDJSON stream", status: "completed" },
            { content: "Map events to UI messages", status: "in_progress" },
            { content: "Write fixture tests", status: "pending" },
          ] },
        });
      }, delay + 600);
      sched(() => { if (stopped) return; handle({ type: "tool.result", id: todoId, status: "ok", summary: "" }); }, delay + 680);

      // Task* tools → tasks banner. Create three, then walk #1 in_progress → completed.
      const taskSubjects = ["Parse NDJSON stream", "Map events to UI messages", "Write fixture tests"];
      taskSubjects.forEach((subject, i) => {
        const tcId = nid("tc");
        sched(() => {
          if (stopped) return;
          handle({ type: "tool.use", id: tcId, name: "TaskCreate", status: "running", input: { subject: subject, description: subject } });
          handle({ type: "tool.result", id: tcId, status: "ok", summary: "Task #" + (i + 1) + " created successfully: " + subject });
        }, delay + 700 + i * 40);
      });
      const tuId1 = nid("tu");
      sched(() => { if (stopped) return; handle({ type: "tool.use", id: tuId1, name: "TaskUpdate", status: "running", input: { taskId: "1", status: "in_progress", activeForm: "Parsing NDJSON stream" } }); handle({ type: "tool.result", id: tuId1, status: "ok", summary: "Updated task #1 status" }); }, delay + 900);
      const tuId2 = nid("tu");
      sched(() => { if (stopped) return; handle({ type: "tool.use", id: tuId2, name: "TaskUpdate", status: "running", input: { taskId: "1", status: "completed" } }); handle({ type: "tool.result", id: tuId2, status: "ok", summary: "Updated task #1 status" }); }, delay + 1100);

      // AskUserQuestion → routed through the permission hook → interactive question card.
      // Reproduces the real-world RACE: the HTTP permission hook (question.request) can land BEFORE
      // the ndjson tool.use. The late tool.use must NOT spawn a duplicate card (which would then
      // render "failed" off the deny-trick result). See the toolUse race guard.
      const askId = nid("ask");
      sched(() => {
        if (stopped) return;
        handle({ type: "question.request", requestId: askId, questions: [
          { question: "Which test framework should the fixtures use?", header: "Framework", multiSelect: false,
            options: [ { label: "xUnit", description: "Already referenced by the test project." }, { label: "NUnit", description: "Adds a new dependency." } ] },
          // second question, multiSelect — exercises the multi path (toggle on/off, several picks in
          // the summary) next to the single-select one in the same card
          { question: "Which suites should run in CI?", header: "Suites", multiSelect: true,
            options: [ { label: "Unit", description: "Fast, runs on every push." }, { label: "Integration", description: "Needs a CLI on the runner." }, { label: "UI smoke" } ] },
        ] });
      }, delay + 690);
      sched(() => { if (stopped) return; handle({ type: "tool.use", id: askId, name: "AskUserQuestion", status: "running", input: { questions: [{ question: "Which test framework should the fixtures use?" }] } }); }, delay + 740);

      // Bash command permission card — gets the "Always" button (command/MCP only)
      const bashId = nid("perm");
      sched(() => {
        if (stopped) return;
        handle({ type: "tool.use", id: bashId, name: "Bash", status: "running", input: { command: "npm run build & npm test" } });
        handle({
          type: "permission.request", requestId: bashId, toolName: "Bash", canApproveAlways: true,
          input: { command: "npm run build & npm test", description: "Build then test" },
          approveAlwaysSuggestions: ["npm run build", "npm test"], // nested → split into two patterns
        });
        pendingResolvers[bashId] = () => {}; // decide → card collapses; turn continues via the edit below
      }, delay + 695);

      // Edit permission card with inline diff — NO "Always" button (file edits use the diff flow)
      const reqId = nid("perm");
      sched(() => {
        if (stopped) return;
        handle({
          type: "permission.request",
          requestId: reqId,
          toolName: "Edit",
          input: { file_path: "src/Program.cs" },
          // when "Review edits in the editor" is on, render the file card (Open in editor / Reject all)
          editInEditor: state.reviewEditsInEditor,
          hunkCount: 2,
          diff: {
            path: "src/Program.cs",
            startLine: 12, // demo: edit sits partway into the file
            oldText:
              "using System;\n\nclass Program {\n    static void Main() {\n        Console.WriteLine(\"Hello\");\n    }\n}",
            newText:
              "using System;\n\nclass Program {\n    static void Main() {\n        Console.WriteLine(\"Hello, Claude!\");\n        Console.WriteLine(\"Done.\");\n    }\n}",
          },
        });
        // resume after decision: store the continuation
        pendingResolvers[reqId] = (behavior) => continueTurn(aId, reqId, behavior);
      }, delay + 700);

      // auto-approved edit (acceptEdits/bypass): pre-decided green card, no buttons,
      // upgrades to "applied" on tool.result — same look as an approved edit
      const autoId = nid("auto");
      sched(() => {
        if (stopped) return;
        handle({ type: "tool.use", id: autoId, name: "Write", status: "running", input: { file_path: "src/Notes.md" } });
        handle({
          type: "permission.request", requestId: autoId, toolName: "Write", autoApproved: true,
          input: { file_path: "src/Notes.md", content: "# Notes\n\nAuto-approved write.\n" },
          diff: { path: "src/Notes.md", startLine: 1, oldText: "", newText: "# Notes\n\nAuto-approved write.\n" },
        });
      }, delay + 760);
      sched(() => { if (stopped) return; sendIn("permission.result", { requestId: autoId, status: "applied" }, 0); }, delay + 900);

      // show_path / show_image: Claude points the user to a folder, a file and an image
      const shows = [
        { name: "mcp__vsbridge__show_path", input: { path: "C:\\Projects\\SampleShop\\publish", caption: "The published build." },
          summary: "Shown to the user as a folder card with an Open button: C:\\Projects\\SampleShop\\publish" },
        { name: "mcp__vsbridge__show_path", input: { path: "C:\\Projects\\SampleShop\\reports\\coverage.html" },
          summary: "Shown to the user as a file card with an Open button: C:\\Projects\\SampleShop\\reports\\coverage.html" },
        { name: "mcp__vsbridge__show_image", input: { path: "C:\\Projects\\SampleShop\\docs\\checkout-flow.png", caption: "Checkout flow after the change." },
          summary: "Shown to the user, embedded in the chat: C:\\Projects\\SampleShop\\docs\\checkout-flow.png" },
      ];
      shows.forEach((s, i) => {
        const sid = nid("show");
        sched(() => { if (!stopped) handle({ type: "tool.use", id: sid, name: s.name, status: "running", input: s.input }); }, delay + 950 + i * 60);
        sched(() => { if (!stopped) handle({ type: "tool.result", id: sid, status: "ok", summary: s.summary }); }, delay + 1000 + i * 60);
      });
    }

    function continueTurn(aId, reqId, behavior) {
      if (stopped) return;
      // approved edit "executes" → mark the card applied (host does this on tool.result)
      if (behavior === "allow") sendIn("permission.result", { requestId: reqId, status: "applied" }, 30);
      // fresh assistant block for the continuation after the permission decision
      const aId2 = nid("a");
      sendIn("status", { state: "working" }, 0);
      sendIn("assistant.start", { id: aId2 }, 50);
      const more = "\n\nApplied the edit. The program now prints two lines.";
      const chunks = chunkify(more, 12);
      let delay = 120;
      chunks.forEach((c) => { sched(() => { if (!stopped) handle({ type: "assistant.delta", id: aId2, text: c }); }, delay); delay += 40; });
      sched(() => { if (stopped) return; handle({ type: "assistant.end", id: aId2 }); }, delay + 60);
      sched(() => {
        if (stopped) return;
        // a subagent finished mid-turn → subordinate agent footer (subset of the turn total)
        handle({
          type: "agent.result",
          parentToolUseId: "toolu_mock_agent",
          costUsd: 0.0071,
          turnOutputTokens: 190,
          durationMs: 2600,
        });
        handle({
          type: "turn.result",
          sessionId: state.sessionId,
          costUsd: 0.0123,
          tokens: { input: 1200, output: 340, total: 1540 },
          turnOutputTokens: 340,
          contextTokens: 188900,
          contextWindow: 1000000,
          durationMs: 4200,
          limits: mockLimits(15, 35),
        });
        handle({ type: "status", state: "ready" });
        // the CLI's answer to the get_context_usage request sent at the result
        sendIn("context.usage", { usage: mockContextUsage() }, 250);
        // the CLI delivers its next-prompt prediction a few seconds after the result
        sendIn("prompt.suggestion", { text: "run the program", sessionId: state.sessionId }, 1500);
        // a background task and a background agent outlive the turn (lists above the composer, stop button → background.stop)
        mockBackground = [{ id: "bg-mock", kind: "task", description: "Tail the API log (dotnet watch)" }, { id: "bg-agent", kind: "agent", description: "Review the checkout tests" }];
        sendIn("background.tasks", { tasks: mockBackground }, 300);
      }, delay + 140);
    }

    // shape of WebViewBridge.BuildContextUsage (numbers from a real 2.1.294 /context, scaled up)
    function mockContextUsage() {
      return {
        totalTokens: 188900, maxTokens: 1000000, percentage: 19,
        autoCompactThreshold: 967000, autoCompactEnabled: true, model: "claude-opus-5-5[1m]",
        categories: [
          { name: "System prompt", tokens: 9600, kind: "used" },
          { name: "System tools", tokens: 25600, kind: "used" },
          { name: "MCP tools", tokens: 14600, kind: "used" },
          { name: "MCP server instructions", tokens: 103, kind: "used" },
          { name: "MCP tools (deferred)", tokens: 98100, kind: "deferred" },
          { name: "System tools (deferred)", tokens: 24700, kind: "deferred" },
          { name: "Custom agents", tokens: 374, kind: "used" },
          { name: "Memory files", tokens: 900, kind: "used" },
          { name: "Skills", tokens: 7200, kind: "used" },
          { name: "Messages", tokens: 130600, kind: "used" },
          { name: "Free space", tokens: 778000, kind: "free" },
          { name: "Autocompact buffer", tokens: 33000, kind: "buffer" },
        ],
        memoryFiles: [
          { name: "CLAUDE.md", detail: "Project · C:\\src\\SampleShop\\CLAUDE.md", tokens: 700 },
          { name: "MEMORY.md", detail: "AutoMem · C:\\Users\\dev\\.claude\\projects\\sampleshop\\memory\\MEMORY.md", tokens: 200 },
        ],
        mcpServers: [
          { name: "github", count: 52, tokens: 9800 },
          { name: "postgres", count: 8, tokens: 4800 },
        ],
        agents: [
          { name: "code-reviewer", detail: "project", tokens: 136 },
          { name: "test-writer", detail: "project", tokens: 114 },
          { name: "docs-writer", detail: "user", tokens: 124 },
        ],
        skills: [
          { name: "release-notes", detail: "userSettings", tokens: 373 },
          { name: "dataviz", detail: "builtin", tokens: 480 },
        ],
      };
    }

    function onDecision(msg) {
      if (msg.behavior === "deny")
        sendIn("system.note", { id: nid("n"), text: "Permission denied by user" + (msg.reason ? ": “" + msg.reason + "”" : "") }, 0); // decision #20
      // close the working/permission state and continue (per-request continuation)
      const r = pendingResolvers[msg.requestId];
      if (r) { delete pendingResolvers[msg.requestId]; r(msg.behavior); }
    }

    function chunkify(str, n) {
      const size = Math.max(1, Math.ceil(str.length / n));
      const out = [];
      for (let i = 0; i < str.length; i += size) out.push(str.slice(i, i + size));
      return out;
    }

    // listen to prefers-color-scheme changes for auto
    if (window.matchMedia) {
      const mq = window.matchMedia("(prefers-color-scheme: light)");
      const onChange = () => { if (state.themeMode === "auto") onThemeMode("auto"); };
      if (mq.addEventListener) mq.addEventListener("change", onChange);
      else if (mq.addListener) mq.addListener(onChange);
    }

    return { receive, dispose: () => { stopped = true; clearTimers(); } };
  }

  // -------------------------------------------------------------------------
  // Boot
  // -------------------------------------------------------------------------
  function boot() {
    renderEmptyOrSignin();
    updateModelModeLabel();
    updateStatusbar();
    applyStatus("ready");
    recomputeMaxInputHeight();
    applyHeightClass();
    renderAttachments();
    post("ready", {});
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", boot);
  } else {
    boot();
  }
})();
