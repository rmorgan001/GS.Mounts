# Notices From Pop-out Windows Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A pop-out window's notice button shows the notices in the window that opened it, and leaves the pop-out as it is.

**Architecture:** `AlertCentre` with `Floating` draws plain-script buttons (no Blazor handler) that call `gsmOpenNotices()` in `theme.js`. That calls `gsmShowNotices()` in `window.opener`, which clicks the opener's own badge; failing that, it opens the Notices page in a named full-size window.

**Tech Stack:** Blazor Server (.NET 10), plain JavaScript, xUnit + Shouldly.

**Spec:** `docs/specs/popout-notices.md`

## Global Constraints

- Branch `popout-notices` from `main`; the spec and this plan are committed there.
- The main window's own notice button behaves as before.
- A new window is opened directly in the click, with no trip to the server first.
- Text in the help is in all five languages.

## Review Focus

- The opener was closed, or never existed: the Notices page opens in one full-size window, reused on later clicks.
- The opener has gone to another site: reading it throws; the same fallback, no error left uncaught.
- The opener's panel is already open: it stays open (a second click must not close it).
- The opener is itself a pop-out, or has no badge drawn: the fallback, not a silent nothing.
- The pop-out's connection to the server has dropped: the button still works, being script only.

The first four are checked by the script harness in Task 2; the last by hand.

---

### Task 1: A pop-out's buttons are script buttons

**Files:**
- Modify: `src/GS.Mounts.WebUI/Layout/AlertCentre.razor`
- Test: `tests/GS.Mounts.LocalServer.Tests/AlertTests.cs` (the pages section)

**Interfaces:**
- Produces: when `Floating`, `button.alert-badge` and `button.toast-more` carry `onclick="gsmOpenNotices()"`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("/mount/1/hand")]
[InlineData("/mount/1/actions")]
[InlineData("/mount/1/charts")]
[InlineData("/help")]
public async Task A_pop_out_s_notice_button_sends_the_notices_to_the_window_that_opened_it(string path)
{
    Raise("e");

    var button = Regex.Match(await Page(path), "<button[^>]*class=\"alert-badge\"[^>]*>").Value;

    button.ShouldContain("onclick=\"gsmOpenNotices()\"");
    button.ShouldNotContain("aria-expanded");
}

[Fact]
public async Task The_main_window_s_notice_button_still_opens_its_own_panel()
{
    Raise("e");

    var button = Regex.Match(await Page("/"), "<button[^>]*class=\"alert-badge\"[^>]*>").Value;

    button.ShouldContain("aria-expanded=\"false\"");
    button.ShouldNotContain("gsmOpenNotices");
}
```

- [ ] **Step 2: Run them and see the pop-out cases fail**

Run: `dotnet test tests/GS.Mounts.LocalServer.Tests --filter "FullyQualifiedName~AlertTests"`
Expected: the 4 pop-out cases FAIL; the main window case passes.

- [ ] **Step 3: Implement in `AlertCentre.razor`**

When `Floating`, the badge and the "more" button are drawn with the literal `onclick` attribute and no `@onclick` or `aria-expanded`; their classes, labels and counts are unchanged. Otherwise as now. A pop-out therefore never sets `_open`. Update the comment at the top of the file.

- [ ] **Step 4: Run the same command**

Expected: PASS.

- [ ] **Step 5: Commit** — `A pop-out's notice button no longer opens a panel over it` (includes the spec and this plan).

### Task 2: The script, and the help

**Files:**
- Modify: `src/GS.Mounts.WebUI/wwwroot/theme.js` (inside the closing function, beside `gsmCopy`)
- Modify: `src/GS.Mounts.WebUI/Help/HelpEn.razor`, `HelpDe.razor`, `HelpFr.razor`, `HelpIt.razor`, `HelpZh.razor` (section `id="notices"`)

**Interfaces:**
- Consumes: `onclick="gsmOpenNotices()"` from Task 1.
- Produces: `window.gsmShowNotices(): boolean` and `window.gsmOpenNotices(): void`.

- [ ] **Step 1: Write the harness** in the session scratchpad (not the repo): a Node script that runs `theme.js` in a `vm` context with stub `window`, `document`, `localStorage` and `MutationObserver`, and asserts:
  1. `gsmShowNotices()` with a badge `aria-expanded="false"`: clicks it once, returns `true`.
  2. With `aria-expanded="true"`: no click, returns `true`.
  3. With no badge: returns `false`. The badge is looked for with `.alert-centre:not(.floating) .alert-badge`.
  4. `gsmOpenNotices()` with an opener whose `gsmShowNotices` returns `true`: calls `opener.focus()`, opens no window.
  5. With `opener` null, `opener.closed`, `gsmShowNotices` returning `false` or absent, or access throwing: calls `window.open('notices', 'gs-mounts-main', 'width=1000,height=800')` once and focuses the result if not null.

- [ ] **Step 2: Run it** — `node <scratchpad>/popout-notices.test.js`. Expected: FAIL, `gsmShowNotices` is not a function.

- [ ] **Step 3: Implement the two functions** to those assertions.

- [ ] **Step 4: Run it again.** Expected: all pass. Then `node --check src/GS.Mounts.WebUI/wwwroot/theme.js`.

- [ ] **Step 5: Add to the help's entry about the badge at the top of every page**

| File | Sentence |
|---|---|
| En | In a window of its own, such as the hand control, it opens the panel in the window that opened it, or the Notices page in a new window if there is none. |
| De | In einem eigenen Fenster, etwa der Handsteuerung, öffnet sie die Anzeige im Fenster, das dieses geöffnet hat, oder, wenn es keines gibt, die Seite Meldungen in einem neuen Fenster. |
| Fr | Dans une fenêtre séparée, comme la raquette, il ouvre le panneau dans la fenêtre qui l’a ouverte ou, à défaut, la page Notifications dans une nouvelle fenêtre. |
| It | In una finestra separata, come la pulsantiera, apre il pannello nella finestra che l’ha aperta o, se non c’è, la pagina Notifiche in una nuova finestra. |
| Zh | 在独立窗口（例如手控器）中，它会在打开该窗口的窗口中显示面板；若没有该窗口，则在新窗口中打开通知页面。 |

Use each help file's own names for the hand control and the Notices page where they differ from these.

- [ ] **Step 6: Full check** — `dotnet build` (0 warnings, 0 errors) and `dotnet test --no-build` (0 failed).

- [ ] **Step 7: Commit** — `Show a pop-out's notices in the window that opened it`.

- [ ] **Step 8: In a real browser** (running server, one unread notice): from the actions pop-out the panel opens in the main window and the pop-out is unchanged; with the main window closed a full-size Notices window opens; note whether the main window comes to the front.
