# CodeAstrogator — Claude Code Chat für Visual Studio 2026

VSIX-Extension (VSSDK in-process, net472) **und Standalone-App** (`Standalone/`, .NET 10 + WPF, derselbe Code per Link —
s. NOTES „Standalone app and the host layer“): Chat-Tool-Window auf WebView2-Basis,
das die **Claude Code CLI** integriert (`claude -p --input-format stream-json --output-format stream-json`,
ein Prozess pro Turn, Prompt als eine User-Message via stdin) plus **MCP-Permission-Hook** (`--permission-prompt-tool` → in-process
Localhost-MCP-Server für interaktive Diff-Approvals). Der frühere persistente bidirektionale Modus
(ein langlebiger Prozess über mehrere Turns) wurde in 0.8.0 entfernt — nicht wieder einführen (s. NOTES).
stream-json-**Input** pro Turn (seit 2026-10-08) ist davon unabhängig: eine Message, stdin zu beim `result`,
Prozess endet. **Einzige Ausnahme (2026-10-28):** laufen Background-Tasks, wird der Turn beim `result`
freigegeben, Prozess + stdin bleiben offen, der nächste Prompt geht in denselben Prozess (s. NOTES
„Background tasks outlive the turn") — kein Rückweg zum persistenten Modus.

## Pflichtlektüre vor Änderungen
- `docs/claude-vs-2026-plan.md` — verbindliche Spec (Teil A Architektur, Teil B UI-Kontrakt).
- `docs/NOTES.md` — **Ist-Stand, alle Abweichungen, Kontrakt-Ergänzungen, offene Punkte,
  Build-/Install-Kommandos.** Bei jeder inhaltlichen Änderung mitpflegen!
- **Beide `docs/`-Dateien werden auf Englisch geschrieben** (wie das Changelog; diese `CLAUDE.md`
  bleibt deutsch).
- `CHANGELOG.md` — **Bei jeder inhaltlichen Änderung einen neuen Eintrag ergänzen** (gleiche
  Version wie die Versionsanpassung im Manifest; Format: `## [x.y.z] – YYYY-MM-DD` mit
  Added/Changed/Fixed-Abschnitten). Kein Eintrag ohne Versionsbump und umgekehrt.
  **Die Changelog-Einträge werden auf Englisch geschrieben** (auch wenn die übrige Projektdoku
  deutsch ist).

## Build & Test (NUR VS-MSBuild — `dotnet build` kann die VSIX-Targets nicht)
```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" CodeAstrogator.slnx /t:Restore,Build /p:Configuration=Release /m /v:m
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe" CodeAstrogator.Tests\bin\Debug\net472\CodeAstrogator.Tests.dll
node --check WebUI\app.js   # nach jeder JS-Änderung (analog für WebUI\stage.js, WebUI\seasons.js und WebUI\qr.js)
```
Install: VS schließen → `bin\Release\net472\CodeAstrogator.vsix` doppelklicken.
Standalone: `Standalone\bin\<Config>\net10.0-windows10.0.19041.0\win-x64\CodeAstrogator.exe [Ordner]` (baut die Solution mit).
UI isoliert testen: `WebUI\index.html` im Browser (Mock-Adapter simuliert komplette Turns).

## Versionierung (Version lebt in `source.extension.vsixmanifest`, `<Identity … Version="x.y.z">`)
**NICHT automatisch hochzählen.** Wenn Arbeit geleistet wurde, am Ende des Turns den User per
**interaktiver Frage** (AskUserQuestion) fragen, ob/wie die Version steigen soll — Optionen:
- **Dont change** — Version bleibt.
- **Patch** (+0.0.1).
- **Minor** (+0.1.0; Patch → 0) — für größere Änderungen / neue Features.
- (Freitext via „Other"/TUI für eine eigene Eingabe, z. B. Major `x.0.0`.)

Erst nach der Antwort die Version im selben/nächsten Turn editieren und in der Zusammenfassung nennen.
Sparsam bleiben — der User fand häufige Minor-/Patch-Bumps zu viel.

**Vor** den beiden Fragen **immer die geplante Commit-Message in den Chat-Verlauf schreiben**
(als Vorschau, damit der User sie sieht) — **danach** die zwei Fragen stellen.

**Direkt zusammen mit der Versionsfrage** (idealerweise im selben `AskUserQuestion`-Aufruf als
zweite Frage) **immer auch fragen, ob alle aktuellen Änderungen committet und gepusht werden
sollen** — Optionen z. B. **Commit + Push**, **Nur Commit**, **Nein**. Bei „Ja": auf dem
Branch **`develope`** committen (nicht direkt auf `main`; Branch anlegen, falls er noch nicht
existiert), Commit-Message mit der `Co-Authored-By: Claude …`-Zeile abschließen, dann gemäß
Antwort pushen. Erst nach der Antwort ausführen.

**Branch-Modell (verbindlich):** `main` = immer der Stand des **aktuell veröffentlichten Release**;
`develope` = **alle laufenden Änderungen** (Versions-Bumps + Changelog-Einträge sammeln sich hier).
Der **User** mergt `develope → main` und veröffentlicht das Release, **wenn er es für reif hält** —
**niemals eigenmächtig nach `main` mergen oder ein Release veröffentlichen.** Nicht ungefragt einen
PR anlegen; nur auf ausdrücklichen Wunsch.
**Ein Tag `v<Version>` auf `main` veröffentlicht das Release automatisch** (`.github/workflows/release.yml`, Extension + App,
danach Upload der VSIX in den VS Marketplace per Trusted Publishing, `vs-publish.json`)
— deshalb auch **niemals eigenmächtig einen `v*`-Tag anlegen oder pushen.**

## Architektur in einem Satz je Schicht
**`Bridge/ChatHost.cs`** = das Programm um den Chat (Workspace, Editor, Theme, Updates, Settings-Logik) mit zwei
Implementierungen: `Services/VsChatHost` (Extension) und `Standalone/StandaloneHost` (App). VS-APIs nur in
`Services/Vs*.cs`, `Editor/`, `ToolWindows/ClaudeChatWindow.cs` und im Package — sonst baut die App nicht mehr.
Datenordner immer über `Core/AppInfo.DataDir`.
`WebUI/` (single-page, dependency-frei, §3-Nachrichten-Kontrakt) ↔ `Bridge/WebViewBridge.cs`
(Kontrakt host-seitig, UI-Thread-Marshaling, alles was die Chats teilen; **`Bridge/ChatPlaces.cs`** = Leiste/Verlauf/Archiv,
**`Bridge/ChatSharing.cs`** = dieselben Chats in mehreren Fenstern) + **`Bridge/ChatSession.cs`**
(ein Chat der Header-Leiste, bis zu 10; Nachrichten tragen `tab` — s. NOTES „Chat tabs"; ausgelagert und ohne VS testbar:
**`Bridge/RemoteControl.cs`** und **`Core/EditReview/TurnReviews.cs`**) → `Core/` (UI-frei + getestet: NdjsonParser,
ClaudeSessionService, ClaudeCliProcessHost, **ModelCatalog + ClaudeModelCatalog** (Modell-Liste),
**McpPermissionBridge** (`IPermissionBridge`, in-process MCP-Server; bietet dem Modell außerdem
`show_path`/`show_image` an — **DisplayTools**, s. NOTES „Claude shows a path or an image"), UsageClient, FileLister,
RemoteControlHost, CliSessionReader) — daneben `Services/`
(Theme, Session-Persistenz, **`AstrogatorSettingsStore`** = Einstellungen in `settings.json`),
`Options/` (`AstrogatorOptions`-Snapshot), `ToolWindows/` (WebView2-Pane +
**`AstrogatorSettingsWindow`** = gehostetes Settings-Fenster via Zahnrad → „Advanced options…").

## Harte Regeln / No-Gos (Sicherheit & ToS)
- **Den OAuth-Token aus `~/.claude/.credentials.json` abzugreifen und für eigene
  HTTP-Requests zu verwenden ist ein absolutes No-Go.** Ebenso **keine** direkten Calls an
  interne Endpunkte wie `GET api.anthropic.com/api/oauth/usage` oder andere `/api/oauth/*`.
  Grund: Verstoß gegen die Anthropic Consumer-ToS (die Tokens sind exklusiv für Claude
  Code / Claude.ai), seit Anfang 2026 serverseitig geblockt, **Account-Ban-Risiko**. Auch
  kein Spoofing des Claude-Code-Harness (User-Agent, Client-ID etc.).
- **Sämtliche Anthropic-Kommunikation läuft ausschließlich über das offizielle `claude`-Binary
  als Subprozess.** Usage-/Limit-Daten kommen aus `claude -p /usage` (s. `ClaudeUsageClient`),
  **nicht** aus dem Token. Das frühere Token-Scraping wurde in 0.3.7 bewusst entfernt — nicht
  wieder einführen. Das Plan-Label darf weiterhin aus `~/.claude.json`
  (`oauthAccount.organizationType`) gelesen werden (kein Secret, keine Netzwerk-Calls).
- **Statusline-Hook als Usage-Quelle ist für dieses VSIX nicht nutzbar** (feuert nicht für
  headless `-p`-Turns — 3× gegen CLI 2.1.178 verifiziert). Nicht erneut untersuchen.

## Stolperfallen
- **Velopack-Paket-ID `CodeAstrogatorApp` nie ändern:** Sie ist der Installationsordner unter `%LocalAppData%`, den die
  Deinstallation komplett löscht — mit `CodeAstrogator` wären die Daten der Extension weg.
- **Ein Datenordner für Extension und App (`%LocalAppData%\CodeAstrogator`, s. NOTES „One data folder“):** Den Verlauf nie einfach
  überschreiben — `SessionHistoryStore.Save` übernimmt vorher, was andere Fenster gespeichert haben; jeder Zugriff auf gemeinsame
  Dateien unter `DataLock`. Bevor in einem Chat gearbeitet wird: `ClaimChat`. Tests nur in Temp-Ordnern bzw. mit `CODEASTROGATOR_DATA`.
- Nach UI-Änderungen VSIX neu bauen UND neu installieren (WebUI liegt in der VSIX).
- `session.init` (host→web) leert die Transcript-Ansicht — immer VOR `transcript.load` senden.
- `--resume`-Session-IDs nur bei `num_turns > 0` übernehmen (sonst „No conversation found").
- Settings: lesen/schreiben über `AstrogatorSettingsStore` (eine `settings.json` für Extension und App;
  der alte **WritableSettingsStore** wird nur noch einmal importiert, `SettingsImport`).
  Die Unified-Settings-In-Proc-API (`VisualStudioExtensibility`) wurde entfernt — der Dienst
  wird in VS 2026 NICHT proffered (s. NOTES „Settings"). Settings-UI = `AstrogatorSettingsWindow`.
- Defender-Fehlalarm auf `~/.claude/projects/**.jsonl` (Konversations-Logs, kein Code) ist
  bekannt/harmlos — ggf. Ausnahme für `%USERPROFILE%\.claude\projects`.
- **MCP-Permission-Protokoll (undokumentiert, beim CLI-Update gegentesten — s. NOTES
  „Permission-Hook"):** tools/call-Arg heißt **`input`** (nicht `tool_input`); allow MUSS
  `updatedInput` = das Input-Objekt zurückgeben (**`null` = deny!**); `protocolVersion` der CLI =
  `2025-11-25` (zurückspiegeln); Transport HTTP via **`TcpListener`** (kein URL-ACL); `GET /mcp`
  darf 405 sein. Read-only-Befehle prompten nicht (CLI-Klassifizierer). Permission-Card **ersetzt**
  die Tool-Card gleicher `tool_use_id` (CLI sendet `tool_use` VOR dem Prompt).
- **MCP-Tool-Timeout (versionsabhängig! 2026-06-17 gegen 2.1.178 geprüft):** Das Config-`timeout`-Feld
  in `--mcp-config` **hat Vorrang** vor der Env-Var `MCP_TOOL_TIMEOUT` (umgekehrt zu 2.1.16x). Der
  User-„Prompt timeout" wird daher ins **Config-`timeout`** geschrieben (`McpPermissionBridge.ToolTimeoutMs`,
  via `UpdateToolTimeout` neu geschrieben); Env-Var bleibt nur Fallback. Beide in **ms**.
- **MCP-Transport-Timeout (Fix 2026-06-30 — eigentliche Ursache für „Prompt läuft nach ~5 min ab + retry"):**
  Das Config-`timeout` ist nur ein **Application-Layer**-Limit; der HTTP-Client der CLI (Node/undici) erzwingt
  zusätzlich ein **Transport-Timeout** (~5 min Header/Body-Inaktivität), das `timeout` NICHT aufhebt. Da der
  Server die `tools/call`-Antwort bislang ohne ein einziges Byte offen hielt, brach der Client nach ~5 min ab
  und **wiederholte** den Call. **Lösung:** `tools/call` wird als **SSE gestreamt** (`WriteToolsCallSseAsync`) —
  Header sofort, alle 25 s ein `: keep-alive`, dann das Ergebnis als `data:`-Event → der Inaktivitäts-Timer
  läuft nie ab. Betrifft Permission-Prompts **und** AskUserQuestion (gleicher `tools/call`-Pfad). Beim
  CLI-Update gegentesten, ob die CLI das SSE-gelieferte Tool-Result akzeptiert.
- **Keine modale Schleife im WebView2-Event-Handler** (`ShowModal`/`ShowDialog` direkt aus
  `OnWebMessageReceived`), wenn währenddessen Nachrichten von der Seite gebraucht werden: WebView2
  re-entert seine Handler nicht, `WebMessageReceived` bleibt bis zum Schließen blockiert. Erst per
  `SwitchToMainThreadAsync(alwaysYield: true)` aus dem Callback raus, dann öffnen (s. `options.open`).
- **Live-Konsole der Shell-Cards** liest eine **undokumentierte** CLI-Datei:
  `%TEMP%\claude\<MungePath(cwd)>\<session>\tasks\<task_id>.output` (UTF-8, angekündigt per
  `system/task_started` mit `tool_use_id`, s. NOTES „Live console output", `TaskOutputWatcher`). Beim
  CLI-Update gegentesten; fällt sie weg, zeigt die Card einfach wieder nur das Endergebnis.
- **Checkpoints + Git LFS (2026-10-29):** Die `.gitattributes` des Projekts gelten auch im Shadow-Repo, der
  LFS-Clean-Filter kommt aus der System-gitconfig → ohne Gegenmaßnahme landen LFS-Dateien unkomprimiert in
  `.git/lfs` (von `gc` nie aufgeräumt) und das Größenlimit sieht nur den Pointer (15 GB bei Jan). Deshalb läuft
  **jeder** Git-Aufruf mit `NoLfsClean` (`-c filter.lfs.clean= …`, in `RunAsync` — auch `write-tree` hashte „racily
  clean" Einträge durch den Filter); nur `checkout` behält die Filter (alte Pointer-Snapshots). Nicht
  „alle LFS-Dateien überspringen" — Unity hält auch Prefabs/Szenen in LFS (s. NOTES „Git LFS bypassed everything").
- **Stop von Commands (2026-10-28):** Turn-Stop killt den **ganzen Prozessbaum** der CLI (`ProcessTree.KillTree`
  = `taskkill /T /F`) — ein bloßes `Process.Kill()` ließ laufende Bash/PowerShell-Kinder verwaist weiterlaufen.
  Der Stop-Button pro Shell-Card (`tool.stop`) findet die Shell unter den Kindern von `claude.exe` über deren
  **undokumentierte Kommandozeile** (PowerShell: `cmd.exe … > …\tasks\<task_id>.output`, Bash: `eval '<command>'`,
  s. NOTES „Stopping commands") — beim CLI-Update gegentesten.
- **Remote Control (seit 1.0.0, CLI 2.1.29x+):** läuft als **CLI-Hintergrund-Session** (`claude --bg --resume <id>
  --remote-control <name>`, `Services/BackgroundRemoteSession`) — kein Konsolenfenster; Link aus `claude logs <id>` → QR im
  Panel; Status/Ende über `claude agents --json`; Ende = `claude stop` + `claude rm`; Transcript wird live aus der Session-
  `.jsonl` gespiegelt; überlebt VS (Re-Adopt beim nächsten Start). Endet sie, während VS zu ist (z. B. PC-Shutdown →
  Registry-Eintrag `"state": "done"`), importiert der nächste Start den Verlauf aus der `.jsonl` und `rm`t den Eintrag.
  Ausgabeformate undokumentiert (s. NOTES „Remote Control") — beim CLI-Update gegentesten. **`claude remote-control --help` NICHT aufrufen** (ignoriert `--help`, startet
  einen Server). Ältere CLI ohne `--bg` → alter Konsolen-Weg (`RemoteTerminalLauncher`).
  **Prompts aus dem Panel während Remote (2026-11-23):** die CLI hat dafür keinen Befehl → `claude attach <id>` in einem
  **versteckten ConPTY** (`Core/PseudoConsole`, `Core/RemotePromptSender`): nur bei sichtbarem leerem Eingabefeld (nie in
  einen Freigabe-/Frage-Dialog tippen) und `idle`, Bracketed Paste **nur mit `\n`** (ein `\r` schickt die Zeile sofort ab!),
  Enter erst nach Sichtprüfung, dann nur den `attach`-Prozess beenden (nie den Baum — der Daemon hostet die Session).
  TUI-Verhalten undokumentiert → beim CLI-Update gegentesten (nur mit Wegwerf-`--bg`-Session und lokalem `/context`, kein Modell-Call).
  **Worktree-Sperre (CLI 2.1.33x):** `--bg`-Sessions dürfen im Haupt-Checkout standardmäßig nicht editieren (`worktree.bgIsolation`); die Remote-Session startet deshalb mit `--settings {"worktree":{"bgIsolation":"none"}}` (nur diese Session, keine Datei; `CLAUDE_BG_ISOLATION` reicht der Daemon NICHT durch).
- **Prompt-Suggestions + stream-json-Input (2026-10-08, CLI 2.1.287):** Der Prompt geht als **stream-json-
  User-Message** über stdin (`--input-format stream-json`, `Core/StreamJsonInput`, stdin zu beim `result` — weiterhin
  ein Prozess pro Turn, NICHT der entfernte persistente Modus). Nur so liefert die CLI `prompt_suggestion`
  (Textmodus: erzeugt, aber nie ausgegeben). Die Suggestion kommt 4–11 s **nach** `result`; deshalb endet der
  Turn bei `result` (Session-Service gibt den Turn früh zurück, Restprozess liefert nur noch die Suggestion und
  wird vom nächsten Turn gekillt) — laufen Background-Tasks, bleibt der Prozess mit offenem stdin „idle“ (nächster
  Prompt per stdin hinein, Folge-Turn der CLI wird angezeigt; `--replay-user-messages` markiert, wann die CLI
  einen so geschriebenen Prompt aufnimmt — ein `result` davor gehört zum Folge-Turn, s. NOTES „Background tasks
  outlive the turn").
  Beim CLI-Update gegentesten.
- **Plugins/Skills/MCP-Panel (1.3.0):** alles über `claude plugin … --json` bzw. `claude mcp …` (Text); selbst
  geschrieben werden nur `skillOverrides`/`disableBundledSkills` und `enabled-`/`disabledMcpjsonServers` (s. NOTES
  „Plugins, skills & MCP panel“). Ausgaben undokumentiert/Text → beim CLI-Update gegentesten. Testen **nur** mit
  `CLAUDE_CONFIG_DIR` auf einem Temp-Ordner, nie gegen Jans echte Konfiguration. `claude -p /cost` ist **nicht**
  kostenlos (geht ans Modell).
- **Verlauf, Archiv, Löschfrist (2.0.0, CLI 2.1.355):** Wann Chats gelöscht werden, entscheidet **`cleanupPeriodDays` der CLI** (wir ändern
  es nur in `~/.claude/settings.json`); was die CLI nicht mehr hat, löschen wir auch — **nur mit Beleg** (`Core/ChatLifetime`, nie bei
  fehlendem Ordner). Archiv-Markierung = `projects/<projekt>/<id>/archived.json` der CLI (undokumentiert, SDK 0.3.355 →
  beim CLI-Update gegentesten). Tests nur in Temp-Ordnern oder mit Kopien, nie gegen echte Verläufe
  (s. NOTES „Chat strip, history and archive“).
- **Login/Logout (2026-11-23, CLI 2.1.319):** nur über `claude auth status --json | login | logout`
  (`Core/ClaudeAuth`, `Bridge/AuthController`). `claude auth login` übergibt die URL mit localhost-Callback an
  **`BROWSER`** (wir setzen ein Capture-Skript → Button „Open sign-in page“), druckt eine zweite URL (Code-Seite →
  QR + Code-Feld, Code geht per stdin rein). Verhalten undokumentiert → beim CLI-Update gegentesten. Testen **nur mit
  `CLAUDE_CONFIG_DIR` auf einem Temp-Ordner** — nie Jans echte CLI ausloggen. Abgelaufener Login im Turn:
  Assistant-Message mit `"error": "authentication_failed"` (s. NOTES „Sign-in“).
- Geprüft gegen CLI **2.1.178** (Voll-Re-Verifikation 2026-06-17 — s. NOTES Kopf); `--effort`,
  `--permission-mode`-Werte, MCP-Permission-Protokoll + **-Timeout-Deliverer** (s. o.) und das Format
  des `/usage`-Report-Texts (Usage-Meter via `claude -p /usage --output-format json` — s.
  `ClaudeUsageClient`) beim CLI-Update gegentesten.
