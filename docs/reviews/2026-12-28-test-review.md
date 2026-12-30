# Review of the LocalServer tests, 2026-12-28

Asked for by the owner: are all the tests needed? This is the list as written, when nothing had been removed or
changed. It was made on the local branch `mark-notices-read`, where the run it describes passed: LocalServer 3,775
passed, 1 skipped, in 12.5 minutes on a computer with 32 threads. What was done afterwards is under **What was done**.

All 262 files were read, in three groups (A, B and C below). Findings come from reading; none has been confirmed by
breaking the code and running the test. A few of the strongest were checked a second time.

## What was done

The owner, the same day: "yes, split the slow groups and fix those tests".

- **Split.** `PecResyncEngineTests` into four classes and `FlipAndMoonTests` into three, with every test kept. The
  LocalServer run went from 12.5 minutes to about 4 on the same computer (3.9, 3.9 and 4.5 in three runs, each
  with 3,777 passed and 1 skipped).
- **Cannot fail: all 47 fixed.** Each was seen to fail with the behaviour broken. None of the findings was wrong.
- **Against the clock: 18 fixed.** Two left: the pulse timing test's limits, which the owner decided to keep, and one
  in `SixMountLoadTests` that the report advised leaving.
- **A fault in the program,** shown by the first run after the split: a park marked the mount parked, and saved that,
  before the park was over, and until then commands were refused. `AtPark` is now true only once the park is over.
- **One rewritten test assumed too much,** also shown by the faster run: it held that a still mount's right
  ascension never steps back. It can, by the link delay, when a new sample takes over from a position carried forward.
- **Program code changed to let tests in,** behaviour the same: `WindowsSpeech.Listed` and an optional `lanAddress`
  for `ServerSetup`.
- **Not done that day:** the duplicates, the extra theory cases and the brittle tests. No test was deleted then. The
  duplicates marked sure were taken the next day (below); the rest stand.

### 2026-12-29: the duplicates marked sure

The owner: "Trim the duplicates. Your test review from December 28 (docs/reviews/2026-12-28-test-review.md) already
lists tests that can go without losing coverage."

Each finding marked sure in the three lists of duplicates was checked against the code as it then stood. 28 of the 35
were taken, which removed 33 test cases; findings marked likely were not looked at. In the table, A, B and C are the
groups below; class names are given without their ending "Tests", long test names are cut short with "...", and a
counterpart with no class named is in the same file.

| Finding | Test removed | Counterpart |
|---|---|---|
| A 7 | MountHealthViewModel: The_notices_page_opens_on_one... | Alert: a tab for each mount; the Unread count |
| A 12 | ClosingMarksRead: A_message_that_no_notice_tells_of... | NoticeColour: a box that no notice tells of |
| A 18 | WatchdogPage: A_setup_page_has_the_card | Park_is_greyed_out...; CardOrder: Advanced_is_next_to... |
| A 20 | ClientWatchdogGone: An_open_browser_with_no_action... | It_warns_before_and_parks_at_the_gone_time |
| A 22 | ClientActivity: Reset_forgets_that_any_call_was_made | Clearing_also_forgets_that_a_call_was_made |
| A 27 | PhonePage: Every_phone_string_is_in_all_five... | Language: every text is translated |
| A 28 | HandControlActions: The_address_of_each_page... (3) | the actions, gauges, settings and address tests |
| A 30 | HandControlHost: A_phone_cannot_open_the_full_pages... | A_phone_is_shown_the_keypad_then_the_page... |
| A 31 | AccessPin: A_right_PIN_clears_the_count_of_wrong_ones | HandControlGuard: a few wrong PINs, then right |
| B 1 | AutoHomeDialog: The_dialog_closes_when_the_search_ends | A_search_stopped_by_something_else_says_so |
| B 2 | DriverDefault: Every_Can_switch_shows_True... | CanSettings: Setup_shows_every_Can_on... |
| B 3 | DriverDefault: A_saved_switch_is_shown_as_saved | CanSettings: Setup_shows_every_Can_on... |
| B 4 | CanSettings: Every_Can_is_on_to_start_with | Setup_shows_every_Can_on_and_keeps_a_change |
| B 5 | ComRegistration: The_ProgId_ends_in_what_it_is... | the six telescopes and six API classes tests |
| B 8 | RegisterServer: The_settings_page_offers_it... | RegisterNeeded: one Register button, no dialog |
| B 9 | RegistrationCheck: The_settings_page_offers_the_check | RegisterNeeded: one Register button, no dialog |
| B 15 | EnvironmentFile: the `C:\Users\<name>\Documents` row | NameMask (Infrastructure): the same input |
| B 16 | SessionLogEntries: A_hand_control_entry_has_the_columns... | The_hand_control_writes_GSServer_s_hand... |
| B 17 | SiteHorizon: Deleting_the_site_for_a_slot_leaves_it... | SiteHorizonKept: Deleting_the_site_leaves... |
| B 20 | VisibleTabs: Every_tab_shows_to_start_with | Setup_keeps_the_choices |
| B 21 | VisibleTabs: The_main_tab_and_setup_cannot_be_hidden | The_pages_are_told_and_leave_the_tabs_out |
| B 22 | WizardPage: Every_wizard_key_is_in_all_five_files | Language: every text is translated |
| B 23 | WizardViewModel: Nothing_is_saved_before_Finish | Finish saves once; Cancel saves nothing |
| C D1 | DriftCardPage: Every_new_word_is_in_each_language (4 rows) | Language: every text is translated |
| C D2 | DriftAlign: A_mount_that_stops_tracking_while_a_knob... | A_stage_that_fails_leaves_no_error... (false) |
| C D7 | PecOutOfStepWords: the (PecCard.razor, Note) row | the tests that draw the PEC card and its reason |
| C D11 | SecondReview: the Shared row, a client changing the site | SiteSlot: a client changes latitude, elevation |
| C D12 | ReviewOfSupportAndAlert: The_link_s_fault_clears... | HealthEndToEnd: a serial fault long after one |

The case of C D1 that stays, the English one, is now `The_listed_drift_and_pole_clock_words_are_in_the_English_file`.

Marked sure and left in place:

- A 1: only this test holds a notice read at the very instant it was raised.
- A 3: the counterpart does not call `AcknowledgeAll()`, which the test goes through.
- A 11: the counterpart sets the box's class itself; the test also checks that it is `message` when none is given.
- A 21: a merge, which needs a line added to a test that stays.
- B 7: neither counterpart checks that the page still has the advanced section.
- C D5: a merge; only this test has the refusal to start a capture while the mount's own correction is on.
- C D9: the counterpart writes the keys out itself and does not go through `MissingKey` and `MeasurementMissingKey`.

### 2026-12-30: the ones marked likely

The owner asked about them, and then: "yes, remove the 16 and merge". Each was compared with its counterpart, by
reading: 16 could go as they stood (17 cases), 23 could go once a line is added to the test that stays, and 4 are to
be kept. The 16 are gone. The 23 have not been taken.

| Test removed (class) | What stays for it |
|---|---|
| AlertHealth: A_logged_error_of_a_mount_is_an_event... | the repeated error; an event colours for one minute |
| Alert: Clearing_read_from_the_page_keeps_what_is_still_so | NoticeService and Alert: clearing and reading |
| VersionChangeAlert: Not_acknowledged_it_is_raised_again... | Three_starts_without_acknowledging... |
| VersionChangeAlert: Acknowledged_after_it_was_raised_again... | the other three acknowledging tests |
| ClosingMarksRead: With_the_setting_off_a_closed_message... and the `true` row | The_X_of_a_message_box... |
| ClosingMarksRead: With_the_setting_off_closing_a_corner_message... | The_X_of_a_corner_message... |
| PhoneReview: A_channel_switched_off_sends_nothing... | the two "No_cleared" tests of a channel off |
| PhoneReview: Many_messages_held_by_a_limit_go_as_one | Alerts_that_came_while_a_limit_held_the_channel... |
| Voice: The_server_s_voice_switch_is_on_unless_turned_off | Beep: The_settings_page_keeps_the_voice_switch |
| VoiceArea: Every_area_is_spoken_unless_turned_off | the two tests of the Voice section's boxes |
| GuidedTour: Tours_are_on_unless_switched_off | The_settings_page_keeps_the_switch |
| GuidedTour: The_server_settings_offer_the_switch | ...offer_the_wizard_guide_beside_the_tours |
| EnvironmentFile: the `C:\Program Files` row and the empty-name row | NameMask (Infrastructure) |
| PecFormat: A_damaged_curve_file_is_logged_and_left_out... | the `{ not json` row, and two asserts of the log line |
| PerformanceAction: The_five_actions_are_listed_in_order | PointingModelSwitch and Telescope: the action list |

## Totals

| What | Findings | Test cases that could go |
|---|---|---|
| Cannot fail, or passes with the behaviour broken | 47 | 2 |
| Breaks the rule against trusting the clock | 20 | 0 |
| Duplicate | 75 | 90 |
| Extra theory cases | 63 | 115 |
| Brittle (fails after a harmless change) | 79 | 0 |

At most 207 of 3,776 cases could go, about 5%.

## Where the time goes

xUnit runs one class's tests one at a time and many classes at once, so the slowest class sets the length of the run.

| Class | Cases | Seconds |
|---|---|---|
| PecResyncEngineTests | 21 | 731 |
| FlipAndMoonTests | 26 | 408 |
| ClientWatchdogSessionTests | 56 | 193 |
| PointingModelCardTests | 66 | 146 |
| PointingPoleDirectionTests | 2 | 122 |
| PecOutOfStepWordsTests | 27 | 91 |

- `PecResyncEngineTests` takes 731 of the run's 751 seconds, and its tests are the last to finish.
- Splitting it into three classes would leave `FlipAndMoonTests` as the longest: about 7 minutes. Splitting that too
  would leave about 3.5 minutes. No test is removed. These are worked out from the timings, not tried. Running more
  at once could slow each test, and a computer with fewer cores, such as CI's, gains less.
- The slow tests wait for a simulated mount that slews in real time, at 4 degrees a second unless a test says
  otherwise. The simulator's `maximumRate` setting goes to 20. It could be raised in slow tests that do not watch a
  slew while it is under way. Not tried.
- Removing cases saves little time, apart from the `/mount/1/actions` cases of `FlipAndMoonTests` (about 167 seconds
  of that class). That shortens the run only once `PecResyncEngineTests` is split.

## Recommended order

1. Split the slow classes.
2. Fix the tests that cannot fail. Until then those behaviours are not really tested, and fixing them may show a
   fault in the program.
3. Fix the clock-trusting tests.
4. Remove duplicates and extra cases only where marked "sure", if at all.
5. Leave the brittle tests until one gets in the way.

## Group A test review: notices, health, phone, hand control, watchdog, voice, gamepad, tray

Scope: the 85 files in A-files.txt (23,499 lines). All were read. Nothing was run, changed or removed.
Every finding is from reading the code, so none has been confirmed by breaking the behaviour and running the test.
All files are under `tests/GS.Mounts.LocalServer.Tests/`.
Format: file:line, test, evidence, recommendation, cases saved, sure or likely.

### Totals

- 1 Duplicate; 38; saves 46 (16 sure, 30 likely)
- 2 Extra cases; 32; saves 51
- 3 Brittle; 38; saves 0 (19 worth rewriting or loosening, 19 to keep)
- 4 Hollow; 19; saves 1, counted here only
- 5 Clock; 7; saves 0

Cases saved: 98 in all.

### 4 HOLLOW (faults: fix these first)

1. BeepTests.cs:138 `A_slew_that_is_aborted_does_not_beep_even_with_the_voice_off`. The announcer is never shown the
   slew: `Slew()` calls `Watch` before the slew starts, and the next `Watch` comes after `AbortSlew` has brought the
   axes to rest, so it sees rest then rest and passes with `SlotNarrator.Interrupted` deleted. Rewrite: call `Watch`
   once while the slew is under way, before aborting. 0. sure
2. BeepTests.cs:152 `Nothing_beeps_while_beeps_are_not_allowed`. With slot voice off and beeps off,
   `VoiceAnnouncer.Watch` forgets the narrator (VoiceAnnouncer.cs:101-105), so removing the `AllowBeeps` check in
   `Beep()` still passes; and the 4 s window is shorter than this slew (30 degrees at 4 deg/s with 2 deg/s2 is about
   9.5 s), so no completion can be seen at all. Rewrite: turn slot voice on, watch until the slew has ended by
   state, then assert. 0. sure
3. HandControlHostTests.cs:163 `One_configured_mount_is_where_the_list_goes`.
   `list.Headers.Location?.ToString().ShouldEndWith("hc/1")` skips the whole assertion when there is no Location
   header. Rewrite: assert the header is there. 0. sure
4. HandControlHostTests (all 6 tests), HandControlInstallTests.cs:202, :218, :329, HttpsHostTests.cs:111. They
   `return` early on a computer with no LAN address and count as passed. Rewrite: a visible skip. 0. sure
5. HandControlSessionTests.cs:373 `A_goto_started_elsewhere_lets_go_of_the_moves_the_page_holds`. It asserts only
   that nothing was reported lost, which the goto flag guarantees by itself, so it passes if the held move is never
   stopped. Rewrite: assert the axis was sent 0. 0. sure
6. HandControlActionsTests.cs:309 `The_home_page_has_one_list_of_move_rates_and_no_rate_buttons`.
   `ShouldNotContain("<option value=\"11\"")` cannot fail: the settings have only 10 rates, so "ten at most" is
   untested. Rewrite with more than 10 rates. 0. sure
7. HandControlActionsTests.cs:191 `A_message_is_only_ever_in_the_bottom_bar_...`. No razor produces `hc-note` or
   `hc-dots` (CSS only), so the checks at :196 and :208, its only rendered-behaviour checks, cannot fail. Rewrite.
   0. sure
8. UiActionLogTests.cs:78 `Stop_all_is_logged_before_it_stops`. It asserts only that the message exists; no order is
   checked. Rewrite, or rename. 0. sure
9. NoticeServiceTests.cs:206 `The_tray_menu_counts_every_unread_notice`. It never touches `TrayMenu`. Rewrite, or
   rename. 0. sure
10. AlertTests.cs:325 `The_tray_follows_the_open_alerts`. `with { Tooltip = Now().Tooltip }` puts the actual value
    into the expected one, so the tooltip is not tested there. Rewrite. 0. sure
11. AlertHealthTests.cs:249 `An_emergency_stop_colours_nothing`. The alert has no slot, and `AlertHealth.Colours`
    rejects every such alert whatever its key. Rewrite, or remove. 1. sure
12. ClosingMarksReadTests.cs:423 `A_message_at_the_foot_stays_red_where_its_notice_is_red`. Passes if the box has no
    level at all. Removal is already counted in Duplicate 11. 0. sure
13. AlertTests.cs:738 `The_main_window_s_notice_button_goes_to_the_notices_page_and_opens_no_panel`. It never
    asserts that the button is there. Rewrite. 0. likely
14. AlertTests.cs:1193 `The_notices_tour_starts_with_the_mount_tabs_...`. It looks for a bare class name anywhere in
    the page, ignoring case, so "export" is met by the text "Export CSV". Rewrite to match `class="..."`. 0. likely
15. SlotHealthTests.cs:366 `Evaluating_raises_no_alert`. The mount is healthy, so there is nothing that could raise
    one. Rewrite with a red check. 0. likely
16. PageTakenDownTests.cs:91 `No_page_logs_an_error_when_its_answer_has_gone`. No status is checked, so a page that
    is not served also logs nothing. Rewrite. 0. likely
17. PhoneLinksTests.cs:68 `No_link_carries_the_PIN`. `PhoneLinks.For` is never given a PIN, so it could not leak
    one. Remove (not counted in the totals: the PIN is a security rule, decide first). 0. likely
18. VoiceTests.cs:232 `Windows_voices_are_each_listed_once`. It lists the computer's real voices; with no voice
    stored twice it passes without `.Distinct()`, and with no voices it passes empty. Rewrite against a supplied
    list. 0. likely
19. Negative strings that nothing produces (guards of removed things; the tests' other assertions are real):
    AlertTests.cs:715, :747, :789, :800, :1165, :1245-1246; FootButtonTests.cs:56-57; HandControlInstallTests.cs:106
    ("AskEmergency"), :289; TraySupportTests.cs:228 ("support-card", ">Support</h3>"). Also near-empty:
    HandControlActionsTests.cs:169-170 ("Phone", "Desktop") and HandControlPolarTests.cs:94-95. Keep or tidy. 0.
    likely

### 5 CLOCK

1. BeepTests.cs:145 and :156 (tests at :138 and :152). A fixed 4 s busy loop, then "nothing beeped". See Hollow 1
   and 2. Wait for the state instead. sure
2. HandControlPageTests.cs:237 `The_pad_cannot_be_pressed_until_the_rate_chosen_on_this_phone_has_been_read`.
   `Task.Delay(600)`, then "still disabled": a too-early enable can slip past on a slow computer. Count page renders
   instead. sure
3. HandControlPageTests.cs:469 (`Delay(100)`) and :555 (`Delay(200)`) after refusals that are already synchronous.
   Delete the delays. likely
4. HandControlPageTests.cs:191-196 `Promptly`: a 15 s limit against a 30 s hold (:91). Hold until set and allow 30
   s. likely
5. HandControlOptionTests.cs:111 and :137. `Task.Delay(200)` before a state check; the comment says the pause
   decides nothing. Delete. likely
6. LostLinkTests.cs:60 `Clients_are_disconnected_and_can_connect_again_later`. `Thread.Sleep(3500)` then a check. It
   is a lower limit, so not flaky, but against the rule. Retry the connect instead. likely
7. HealthGuidingTests.cs:38 `Guiding_and_stopping_do_not_turn_the_pulse_latency_check_red`. One go at a real-time
   latency limit. You said on 2026-12-25 to leave the pulse timing limits: keep, noted only. likely

### 1 DUPLICATE

1. AlertHealthTests.cs:164 `Reading_clears_an_event_even_once_it_is_over`: contained in :174
   `A_repeat_after_reading_is_listed_again_and_colours_again`. remove, 1, sure
2. AlertHealthTests.cs:138 `A_logged_error_of_a_mount_is_an_event_...`: same one-minute event path as :127; the
   key's kind is pinned at AlertCatalogTests.cs:86-90 and repeats at :150. remove, 1, likely
3. AlertTests.cs:143 `Clear_resolved_removes_only_those`: contained in NoticeServiceTests.cs:129
   `Clear_read_removes_what_is_read_and_over`. remove, 1, sure
4. AlertTests.cs:1367 `Clearing_read_from_the_page_keeps_what_is_still_so`: contained in AlertTests.cs:811 with
   :1005. remove, 1, likely
5. AlertTests.cs:374 `Each_level_has_its_own_picture` (3 cases): compares only with the plain icon; :528 and :555
   cover it, and it pins one pixel. remove, 3, likely
6. AlertTests.cs:1238 `A_notice_has_no_go_to_mount_link_and_its_logs_link_is_the_session_log`: the link is pinned by
   the pattern in :772; its negatives cannot fail. remove, 1, likely
7. MountHealthViewModelTests.cs:166 `The_notices_page_opens_on_one_mounts_notices`: contained in AlertTests.cs:1135
   and :1226. remove, 1, sure
8. VersionChangeAlertTests.cs:101 `Not_acknowledged_it_is_raised_again_at_the_next_start`: contained in :115.
   remove, 1, likely
9. VersionChangeAlertTests.cs:213 `Acknowledged_after_it_was_raised_again_...`: same as :139, given the `Pending`
   check at :185. remove, 1, likely
10. NoticeColourTests.cs:265 `The_tray_goes_by_the_worst_thing_still_so` (3 cases): covered by AlertTests.cs:322 and
    NoticeServiceTests.cs:196. remove, 3, likely
11. ClosingMarksReadTests.cs:423 `A_message_at_the_foot_stays_red_where_its_notice_is_red` (2): superseded by
    NoticeColourTests.cs:221. remove, 2, sure
12. ClosingMarksReadTests.cs:436 `A_message_that_no_notice_tells_of_keeps_its_own_colour`: contained in
    NoticeColourTests.cs:212, case (null, null, "message", ""). remove, 1, sure
13. ClosingMarksReadTests.cs:241 `With_the_setting_off_a_closed_message_is_left_unread`, and the `true` case of
    :230: both contained in the theory at :270. remove, 2, likely
14. ClosingMarksReadTests.cs:319 `With_the_setting_off_closing_a_corner_message_...`: contained in
    VersionChangeAlertTests.cs:506 with AlertTests.cs:281-316. remove, 1, likely
15. PageTakenDownTests.cs:107 `The_setup_page_of_a_connected_mount_is_served_with_its_message`: same as
    NoticeTests.cs:167 and :187. remove, 1, likely
16. SupplyVoltageTests.cs:52 and :93: the same path through the real 10 s timer. merge, 1, likely
17. HealthFactsTests.cs:92 `A_link_given_up_is_a_fault`: same setup as LostLinkTests.cs:35; move the `LostToFault`
    assertion there. merge, 1, likely
18. WatchdogPageTests.cs:275 `A_setup_page_has_the_card`: contained in :133, which renders the same page and asserts
    inside that card. remove, 1, sure
19. WatchdogPageTests.cs:320 `The_panel_reports_the_watchdog_line_...`: asserts only null when not connected; the
    connected half is in :588. merge, 1, likely
20. ClientWatchdogGoneTests.cs:571 `An_open_browser_with_no_action_is_not_presence`: passes 31 minutes and expects
    ["park"], exactly as :44 does; no browser is opened, despite the name. Safety rule: better rewritten to really
    open a page; otherwise remove. 1, sure
21. ClientWatchdogExitTests.cs:593 `A_client_whose_program_cannot_be_read_is_said_once_for_the_registry_...`: same
    setup and same log line as :538; only `ReportUnreadable(7).ShouldBeFalse()` is new. Move that line to :538.
    merge, 1, sure
22. ClientActivityTests.cs:137 `Reset_forgets_that_any_call_was_made`: contained in :116, since `Clear()` calls
    `Reset()` and the assertions are the same. remove, 1, sure
23. ClientActivityTests.cs:211 `A_slot_with_the_watchdog_off_keeps_no_stamps`: contained in
    ClientWatchdogSessionTests.cs:604. remove, 1, likely
24. PhoneOutboxTests.cs:263 `A_rate_limit_that_is_already_over_waits_a_moment_before_the_next_try`: contained in
    PhoneReviewTests.cs:501. remove, 1, likely
25. PhoneReviewTests.cs:340 `A_channel_switched_off_sends_nothing_that_was_waiting`: contained in :618. remove, 1,
    likely
26. PhoneReviewTests.cs:311 `Many_messages_held_by_a_limit_go_as_one`: same "more than 3 waiting go as one" path as
    :738. remove, 1, likely
27. PhonePageTests.cs:102 `Every_phone_string_is_in_all_five_languages`: wholly contained in LanguageTests.cs:72.
    remove, 1, sure
28. HandControlActionsTests.cs:120 `The_address_of_each_page_of_its_own_serves_that_page` (3): the same "current"
    mark is asserted at :60, :164 and :213, the addresses at :93. remove, 3, sure
29. HandControlInstallTests.cs:126 `The_Overview_warns_of_an_address_that_is_shut_out_...`: contained in
    HandControlGuardTests.cs:316 (and PhoneLinksTests.cs:59). remove, 1, likely
30. HandControlHostTests.cs:123 `A_phone_cannot_open_the_full_pages_by_asking_for_them_inside_a_page_it_has`:
    asserts only a 404 already asserted in :59; does not test what it is named for. remove, 1, sure
31. AccessPinTests.cs:143 `A_right_PIN_clears_the_count_of_wrong_ones`: contained in HandControlGuardTests.cs:245.
    remove, 1, sure
32. HandControlGuardTests.cs:256 `Many_devices_together_still_reach_the_limit_for_the_whole_network`: largely in
    HandControlReviewTests.cs:114; keep the log-line assertion. merge, 1, likely
33. HandControlReviewTests.cs:132 `A_new_PIN_opens_the_door_again`: covered by HandControlGuardTests.cs:266. remove,
    1, likely
34. HandControlPageTests.cs:625 `A_park_position_picked_by_a_phone_that_is_let_in_is_chosen`: the second half of
    :597 does the same; only "no sheet" is new. merge, 1, likely
35. HandControlActionsTests.cs:314 with HandControlPolarTests.cs:100 and :142: three checks of the one rule
    `.hc-page.hc-polar-on >`. merge :314 into :142, 1, likely
36. VoiceTests.cs:104 `The_server_s_voice_switch_is_on_unless_turned_off`: the default is also asserted through the
    view model at BeepTests.cs:183. remove, 1, likely
37. VoiceAreaTests.cs:88 `Every_area_is_spoken_unless_turned_off`: the page test at :390 fails too if the default
    changes. remove, 1, likely
38. TrayMenuTests.cs:103 `Stop_all_stops_every_mount`: contained in StopConfirmTests.cs:97 but for
    `ShutdownRequested`; move that line there. Neither connects a second mount; SlotManagerTests.cs:63 covers that.
    merge, 1, likely

### 2 EXTRA CASES

1. AlertTests.cs:707: 4 routes, all one layout. 3, sure
2. AlertTests.cs:689: keep "/" and the charts page. 2, likely
3. AlertTests.cs:1033 `An_address_naming_no_mount_opens_the_tab_with_the_worst`: 7 spellings; the parsing is
   unit-tested at :1086. 5, likely
4. AlertTests.cs:1046: 2 cases, same "no mount" result. 1, likely
5. AlertTests.cs:1059: 4 cases; one bad slot and one bad time are enough. 1, likely
6. ClosingMarksReadTests.cs:270: `marks` and `tellsPage` do not interact. 2, likely
7. NoticeColourTests.cs:212: the (null, "status") row takes the same path as (null, null); drop that one (Duplicate
   12 relies on the other). 1, sure
8. NoticeColourTests.cs:221: the Critical case passes `Level=Critical` itself. 1, likely
9. SupplyVoltageTests.cs:72: Degraded and SerialFault are both just "not Connected". 1, sure
10. HealthFactsTests.cs:144: (Manual, "NTP") and (Automatic, "NT5DS") take one path. 1, likely
11. SlotHealthTests.cs:382: 4 languages; the keys are already checked by LanguageTests. 3, likely
12. SafetyTests.cs:79: "sign-out" and "crash" take the identical path (neither contains "exception"). Do not remove:
    change "crash" to "unhandled exception" so the Critical branch is covered. 0, sure
13. AccessPinTests.cs:75: "000", "007", "999". 2, likely
14. AccessPinTests.cs:65: "" and "12" are both the wrong length. 1, likely
15. AccessPinTests.cs:224: "", "nonsense" and "." all fail at the missing dot. 2, likely
16. PhoneAccessTests.cs:36: two network addresses. 1, likely
17. PhoneAccessTests.cs:58: "", "settings", "mount/1" take one path. 2, likely
18. LanGuardTests.cs:94: "127.0.0.1" and "::1". 1, likely
19. LanGuardTests.cs:110: "/hc/" beside "/hc". 1, likely
20. LanGuardTests.cs:137: "/", "/settings", "/slot/1" take one path. 2, likely
21. LanGuardTests.cs:151: the "/_framework/..." row is covered by :215. 1, likely
22. LanGuardTests.cs:206: several bad mount numbers repeat a path. 3, likely
23. LanGuardTests.cs:332: the {host} rows equal the {computer} rows on an ordinary computer. 2, likely
24. HandControlReviewTests.cs:79: three address literals. 2, likely
25. HandControlReviewTests.cs:89: two strange names. 1, likely
26. HandControlActionsTests.cs:93: 6 cases over 3 switch arms. 3, likely
27. HandControlPolarTests.cs:43: the language case adds no path. 1, likely
28. HandControlPolarTests.cs:56: the same for the two mount types. 1, likely
29. HandControlTipTests.cs:19: one card shown on two pages. 1, likely
30. HandControlPageTests.cs:959: "a phone whose PIN has changed" is the same path as "a phone". 1, sure
31. VoiceTests.cs:196: the "" name case can catch nothing the "EQ6-R" case does not. 1, likely
32. VoicePrefixTests.cs:75: "" is covered by "   ", which also needs the trim. 1, sure

Not listed on purpose: theory cases about move rates, headroom limits, stopping and parking.

### 3 BRITTLE

#### Worth rewriting or loosening (harmless change that breaks it)
1. ClosingMarksReadTests.cs:548: pattern over Server.cs; renaming a lambda variable. sure
2. ClosingMarksReadTests.cs:641: exact lines of ServerSettings.razor; reformatting them. sure
3. NoticeColourTests.cs:157: exact CSS with its indentation; reindenting. sure
4. NoticeColourTests.cs:244: `boxes.Count.ShouldBe(13)`; adding a box. sure
5. NoticeTests.cs:148: source line `AddScoped<ViewModels.ClosedNotices>()`; changing the namespace prefix. likely
6. PageFailureTests.cs:157 `No_card_sets_its_error_without_reporting_it`: reads source, and lists only 4 cards.
   PecCard also has `_error` and is missed, so it covers less than its name says. Scan every card. sure
7. LanGuardTests.cs:346: exact JavaScript `r.status===403`; spaces round `===`. sure
8. HandControlActionsTests.cs:75: counts `<HcViewMenu` in source; splitting a file. sure
9. HandControlActionsTests.cs:100: source `case "model": OpenModel();`; reformatting. likely
10. HandControlActionsTests.cs:191: source line `@if (messages.Count > 0)`; renaming the list. sure
11. HandControlActionsTests.cs:225: source `SettingsOnly="true"`; renaming the parameter. likely
12. HandControlActionsTests.cs:273: `Count.ShouldBe(10)` and source text `Shown("PierSide")`; adding a reading. likely
13. HandControlActionsTests.cs:291: source `snap.Axis1.Degrees:F4`; renaming `snap`. sure
14. HandControlInstallTests.cs:155: exact `.qr svg { width:180px; ... }`; resizing the code. likely
15. HandControlInstallTests.cs:167 and :341: exact CSS sizes such as `clamp(44px, 19vh, 68px)`; any layout tweak. sure
16. HandControlInstallTests.cs:275: exact razor attributes; reordering them. likely
17. VoiceTests.cs:360 `The_pages_have_the_options`: "Volume" must appear nowhere on the server page, plus exact
    markup; adding a beep volume, or wrapping a label. likely
18. VoiceAreaTests.cs:390: `boxes.Count.ShouldBe(10)`; adding an area. Count the enum instead. sure
19. TraySupportTests.cs:228: two long English sentences with their tags; any rewording. sure

#### Keep (a deliberate rule, though a harmless edit could break it)
20. ClosingMarksReadTests.cs:514: exact dimming CSS; a different opacity would break it. Could be loosened.
21. ClosingMarksReadTests.cs:572 and :654: copied English; rewording.
22. NoticeColourTests.cs:84, :115, :133: exact colour CSS; reformatting.
23. NoticeTests.cs:235 `A_dialog_keeps_its_own_notification` (6 cases): one-line source checks; reformatting.
24. AlertTests.cs:720: pattern over theme.js; refactoring the script.
25. AlertTests.cs:322, :456, :772, :811, :1126: copied English; rewording.
26. AlertCatalogTests.cs:56, NoticeTests.cs:138 and :255: source scans that guard a rule.
27. HealthSetupTests.cs:99, OverviewHealthTests.cs:138, MountHealthViewModelTests.cs:150: copied English; rewording.
28. WatchdogPageTests.cs:524 (4 cases): parses razor source; moving the timer body to a method.
29. WatchdogPageTests.cs:133: exact `<option value="Park" disabled`; attribute order.
30. StopOneMountTests.cs:72: exact `class="stop stop-one"`; adding a class.
31. HandControlActionsTests.cs:142: parses source for "asked first"; restructuring the handlers.
32. HandControlActionsTests.cs:314 and :322: exact CSS rules; reformatting.
33. HandControlInstallTests.cs:80, :95, :111: exact JavaScript (there is no browser to run it).
34. HandControlPolarTests.cs:100, :131, :142, :156: razor and CSS source; reformatting.
35. HandControlReviewTests.cs:154, :172, :176: exact CSS and JavaScript guarding Stop and the lost-server ping;
    renaming `pingNumber`. Keep, loosen if edited.
36. HandControlTipTests.cs:19: copied tooltip text; rewording.
37. VoicePrefixTests.cs:149: exact label markup; wrapping the text.
38. GamepadTests.cs:386: the pattern needs the gamepad mark to be the last thing in its section; adding anything
    after it.

## Test review, group B (112 files, all read)

Paths are relative to `tests/GS.Mounts.LocalServer.Tests/` unless said otherwise. Nothing in the repository was
changed. No build or test was run.

"cases" is the number of test cases saved if the recommendation is taken. "sure" / "likely" is how certain the
finding is.

Checked for the whole list: Shouldly 4.3.0 string `ShouldContain` / `ShouldNotContain` ignore case by default. This
was
confirmed by loading the DLL from the NuGet cache into PowerShell and calling it.

### Totals

- DUPLICATE; 24; saves 27; 15
- EXTRA CASES; 21; saves 46; 22
- HOLLOW; 19; saves 0 (rewrite); 14 findings sure
- BRITTLE (table rows; some name several tests); 18; saves 0
- CLOCK; 6; saves 0

### HOLLOW (faults)

1. `ResetToDefaultsTests.cs:74` Driver_settings_go_back_to_the_driver_s_defaults..., and `:89`
   Cancel_undoes_a_reset(Driver).
   `ResetPart(Driver)` resets only `DialogFields` (SlotSetupViewModel.cs:851), which is empty for the simulator
   (asserted at AdvancedFieldTests.cs:54), so both pass with the reset doing nothing. The only other caller,
   CommandSetTests.cs:200, checks that something is left alone. **No test checks that the driver dialog's Reset
   changes
   any field.** Rewrite with a driver that has dialog fields. sure
2. `SiteMapLinkTests.cs:65` The_page_has_the_link_opening_a_new_tab..., lines 76-77. `target="_blank"` and
   `rel="noopener noreferrer"` are already on the support and donate links of MainLayout.razor:71,76, so the map link
   needs neither. Rewrite: assert on the one `<a>`. sure
3. `SlotLabelTests.cs:124` The_logs_filter_names_the_slots. `ShouldNotContain(">Mount 1<")` cannot match:
   MultiPick.razor:13
   writes `<input> GS Mount 1` + newline + `</label>`. Nothing else is asserted. Rewrite: require "GS Mount 1"
   inside the
   filter. sure
4. `ServerSetupTests.cs:130` and `:153` (phone address; secure and authority addresses). The positive checks sit
   behind
   `if (address is not null)` / `return`, so a ServerSetup that never gives an address passes. Rewrite with an
   injected
   LAN address. sure
5. `TelescopeTests.cs:549` Device_state_gives_right_ascension..._in_the_epoch_the_properties_use. SessionHarness uses
   `SameCoordinates`, an identity transform, so J2000 and topocentric are the same numbers. Rewrite with a transform
   that
   shifts (keep the test). sure
6. `MountOptionTests.cs:239` The_setup_page_has_them, line 252: "King" is matched by "Tracking". Rewrite: match the
   box. sure
7. `LayoutRequestTests.cs:111` The_window_holds_the_coordinates_bar..., line 120: "RA" is matched by "Tracking".
   Rewrite. sure
8. `GuidedTourTests.cs:172` line 178: `ShouldContain("Tour")` is already true from "quick-start-tour" on line 177.
   Delete
   or assert the button's words. sure
9. `HelpTests.cs:56` line 61: `ShouldNotContain("STOP ALL</button>")`; the button reads "STOP ALL MOUNTS"
   (Strings.resx:10). Rewrite with the whole name. sure
10. `ChooserNamesTests.cs:113` The_rights_are_read_from_Windows_if_not_given. Only `Should.NotThrow`, so it passes
    if the
    rights are always false (ServerSetup.cs:96). Rewrite: compare with `Environment.IsPrivilegedProcess`. sure
11. Order assertions that pass when the anchor is missing (`IndexOf` = -1): `HeaderTests.cs:56`, `HelpTests.cs:51-52`,
    `GuidedTourTests.cs:92`. Rewrite: assert the anchor is found first. sure
12. `WizardPageTests.cs:114` and `:129`: "Mount 1" / "GS Mount 1" are in MainLayout's menu on every page, so the
    step's
    own mount name is not checked. Rewrite: scope to `wizard-mount`. sure
13. `GpsDialogTests.cs:174` ..._the_sites_page_has_it: the sites page is never opened, and no test in the folder
    checks
    its GPS button. Rewrite: add the sites page check, or rename. sure
14. Negative assertions on strings nothing in `src` produces (guards for removed features):
    `ActionCardTests.cs:70-71`,
    `DataFolderTests.cs:407-408`, `LayoutRequestTests.cs:63`, `AdvancedFieldTests.cs:98`, `CommandSetTests.cs:117`,
    `HeadingAndDecimalTests.cs:166`, `CoordinateBarTests.cs:140`, `RegisterNeededTests.cs:216-217`,
    `WizardPageTests.cs:188`; also the always-true assert at `GuidedTourTests.cs:262`. Delete the lines (the tests
    stay). sure
15. `DashboardTests.cs:303`: `ShouldContain("Connect")` is matched by "Disconnect", "connected" and so on. Rewrite.
    likely
16. `LayoutTests.cs:62` ..._shows_its_state_as_chips_and_groups_its_buttons: nothing asserts that any state is
    shown; the
    chip check is an absence. The `stack` count does check grouping. Rewrite or rename. likely
17. `ThemeTests.cs:91` The_night_theme_is_red_only: looks only at `#rrggbb`; `#0a0`, `rgb()` or a named green passes.
    Rewrite. likely
18. `RememberedValuesTests.cs:159` The_server_settings_hold_them: sets and reads back in memory only, so passes if
    never
    written to disk. Rewrite with a reload. likely
19. `ServerSetupTests.cs:419`: `ShouldContain("restart")` is met by the notes under both Web port and Network access,
    whichever is lost. Rewrite. likely

### DUPLICATE

- 1; `AutoHomeDialogTests.cs:100` The_dialog_closes_when_the_search_ends; Same steps as `:141`, which waits for the
  close and also asserts Stopped; remove; saves 1; sure
- 2; `DriverDefaultTests.cs:34` Every_Can_switch_shows_True...; Same two asserts as `CanSettingsTests.cs:89-90`;
  remove; saves 1; sure
- 3; `DriverDefaultTests.cs:43` A_saved_switch_is_shown_as_saved; `CanSettingsTests.cs:97` asserts the same (CanPark
  saved false, shown false); remove; saves 1; sure
- 4; `CanSettingsTests.cs:57` Every_Can_is_on_to_start_with; Compares default with default, so "on" is not checked;
  `:86` checks all 18 are on; remove; saves 1; sure
- 5; `ComRegistrationTests.cs:126` The_ProgId_ends_in...; Inside `:67` (telescopes) and `MountApiTests.cs:59`
  (APIs); remove; saves 1; sure
- 6; `ComRegistrationTests.cs:144` Removal_takes_the_earlier_names_too; Differs from `:168` only by the earlier
  keys; merge into `:168`; saves 1; likely
- 7; `LayoutRequestTests.cs:67` A_driver_with_nothing_left...; Same assertion in `SetupDialogTests.cs:96` and
  `CanSettingsTests.cs:150`; remove; saves 1; sure
- 8; `RegisterServerTests.cs:93` The_settings_page_offers_it...; Inside `RegisterNeededTests.cs:205`; remove; saves
  1; sure
- 9; `RegistrationCheckTests.cs:221` The_settings_page_offers_the_check; Inside `RegisterNeededTests.cs:205`;
  remove; saves 1; sure
- 10; `CardOrderTests.cs:106` The_script_that_moves_them_is_served; `:52` fetches the same script; merge the
  `window.gsmCards` assert into `:52`; saves 1; likely
- 11; `ChooserNamesTests.cs:117` ..._registers_nothing_by_itself; Same page as theory `:96`; merge (add the two
  asserts); saves 1; likely
- 12; `AdvancedFieldTests.cs:40` The_simulators_numbers_are_its_advanced_settings; `:48` asserts the same keys
  through `AdvancedFields`, which only leaves out command-set fields; remove; saves 1; likely
- 13; `GuidedTourTests.cs:58` Tours_are_on_unless_switched_off; Same default checked at `:129`; remove; saves 1;
  likely
- 14; `GuidedTourTests.cs:141` The_server_settings_offer_the_switch; Same page as `:87`; merge into `:87`; saves 1;
  likely
- 15; `EnvironmentFileTests.cs:63` and `:56`; `:64` is the input of Infrastructure.Tests `NameMaskTests.cs:21` (1,
  sure). `:67` is as `NameMaskTests.cs:29`; `""` as `:16`/`"Al"` (2, likely); remove, move the other path cases to
  NameMaskTests; saves 3; 1 sure, 2 likely
- 16; `SessionLogEntriesTests.cs:165` A_hand_control_entry_has_the_columns...; `:133` asserts the exact HcMoves
  lines, columns included; remove; saves 1; sure
- 17; `SiteHorizonTests.cs:155` Deleting_the_site_for_a_slot...; `SiteHorizonKeptTests.cs:57` does the same delete
  and asserts more; remove; saves 1; sure
- 18; `ResetToDefaultsTests.cs:89` cases MoveRates, PulseRates; Same restore as `SetupDialogTests.cs:36` and `:53`;
  remove; saves 2; likely
- 19; `SetupTests.cs:266` case ("Latitude","north"); Same input and refusal as `SetupCoordinateTests.cs:78`; remove
  case; saves 1; likely
- 20; `VisibleTabsTests.cs:35` Every_tab_shows_to_start_with; `:46` asserts the same four defaults through Setup;
  remove; saves 1; sure
- 21; `VisibleTabsTests.cs:105` The_main_tab_and_setup_cannot_be_hidden; `:56` asserts main and setup stay with tabs
  hidden; remove; saves 1; sure
- 22; `WizardPageTests.cs:214` Every_wizard_key_is_in_all_five_files; `LanguageTests.cs:72` compares all keys of all
  four languages; remove; saves 1; sure
- 23; `WizardViewModelTests.cs:139` Nothing_is_saved_before_Finish; `:147` (Saves == 1) and `:159` (Saves == 0) both
  fail for an early save; remove; saves 1; sure
- 24; `WizardRulesTests.cs:112` Settings_the_wizard_does_not_show_are_kept; `:73` asserts the same field is kept;
  remove; saves 1; likely

### EXTRA CASES

- 1; `ButtonTipTests.cs:51`, the four non-English files; `LanguageTests.cs:72` asserts equal key sets; saves 4; sure
- 2; `GuidedTourTests.cs:218`, the same four; same; saves 4; sure
- 3; `FlipAndMoonTests.cs:73, 96, 114, 137, 155, 180, 219`: drop `/mount/1/actions`; Same ActionsCard.razor on both
  pages; only the pop-out link differs. Keep both at `:49`; saves 7; likely
- 4; `DataFolderTests.cs:389`: keep `/` and `/help`; DataBanner is only in MainLayout and HelpLayout (note:
  HandControlLayout has none and no case); saves 4; sure
- 5; `DataFolderTests.cs:88` `/datadir`; CommandLine.cs:57 treats `/`, `-` and any case alike; saves 1; sure
- 6; `DataFolderTests.cs:115` `/en`; DataLocation.Resolve does not look at it; saves 1; sure
- 7; `CommandLineTests.cs:45` `/Embedding`; same parsing as CommandLine.cs:57; saves 1; sure
- 8; `DataFolderTests.cs:458` 16 or 32; TrayIcon draws both by the same lines; saves 1; likely
- 9; `EpisodeFormatTests.cs:35` 45, 660, 7260; three branches; 0, 59.9, 60, 3599, 3900 reach all and both edges;
  saves 3; likely
- 10; `DesktopPopOutTests.cs:17` `/help`, `/`; one false path (`/mount/1/charts` stays); saves 2; likely
- 11; `LogsPageTests.cs:79` device Server; device filter also run with Telescope; saves 1; likely
- 12; `CartesDuCielTests.cs:65` `""` or `"ERROR"`; neither has any marker; same refusal; saves 1; sure
- 13; `GuidedTourTests.cs:193` `/settings`; `:434` `/` or `/settings`; same branch of TourSteps.For / SlotOf; saves
  2; likely
- 14; `GpsDialogTests.cs:174` one of reader true/false; the mount setup page does not use the reader; saves 1; sure
- 15; `PanelSwitchTests.cs:205` keep one of 4; none is in PanelLayout.Panels, so all take `!Contains`
  (PanelLayout.cs:76); saves 3; sure
- 16; `PanelSwitchTests.cs:328` keep one of 4 tabs; the bar is drawn only when the tab is Main
  (MountDashboard.razor:71); saves 3; likely
- 17; `NewSlotDefaultTests.cs:35` slot 6; same as slot 2; saves 1; likely
- 18; `RegisterNeededTests.cs:109` "missing", "another folder"; "old name" and "never registered" reach the same
  answer; saves 2; likely
- 19; `WebUiTests.cs:138` app.css, theme.js; `ThemeTests.cs:78` fetches both and reads them; saves 2; sure
- 20; `SetupTests.cs:64` Cancelled; the result is passed through; Cancelled also at `:96`; saves 1; likely
- 21; `WizardViewModelTests.cs:267` Polar; same as GermanPolar (equatorial); saves 1; likely

Row 3 names flipping and parking: those cases test how a button is drawn, not how the mount moves.

Also for 19: the moon, busters, sweeper and eggsound cases are fetched again by `FlipAndMoonTests.cs:306, 315` (4
more,
likely), but only if those brittle tests stay.

### BRITTLE

- `CardButtonHelpTests.cs:121`; renaming a CSS class or reshaping the selector (and the rule's body is never
  checked); rewrite
- `CardOrderTests.cs:52`; reformatting cards.js / app.css; rewrite, keep the rule
- `DesktopCloseTests.cs:86`; renaming a variable or adding braces in Server.cs; rewrite, keep the rule
- `SectionContentTests.cs:32`; renaming `_log` or `timeout` in WebUiHost.cs; rewrite, keep the rule
- `HeadingAndDecimalTests.cs:105`; renaming `_view` or adding a parameter in razor; rewrite
- `FlipAndMoonTests.cs:306, 315`; changing quotes or a variable name in the scripts; rewrite or remove
- `MenuTests.cs:108, 153` (171-174), `:178`; reformatting or reordering CSS declarations; loosen
- `GuidedTourTests.cs:234, 302-418`; reordering classes in razor source; keep (deliberate rule)
- `GuidedTourTests.cs:459`; reads App.razor; also passes if the line is commented out; rewrite against the served
  page
- `WizardPageTests.cs:242`; a wanted global `progress` style fails it; an indented one passes it; rewrite or remove
- `ThemeTests.cs:59, 73, 84`; attribute order, or `"dark"` in place of `'dark'`; loosen
- `UpdateScreenTests.cs:244, 263`; another popup option; another `<li>` on the page; loosen
- `StatusBarTests.cs:69, 96`; `SetupScaleTests.cs:44`; a wrapper element or second class; loosen
- `ServerSetupTests.cs:367`; reordering the classes of the dialog; loosen
- `SetupDialogTests.cs:102-103`; `ResetToDefaultsTests.cs:124`; adding a dialog or a Reset button; keep, or name the
  ones meant
- `ReconnectSetupTests.cs:87-88`; `SetupListTests.cs:171-172`; rewording an English sentence; read the words from
  resx
- `SiteRequiredTests.cs:37`; rewording the message, a literal at MountConnection.cs:147; check the slot name and
  "site" only
- `ActionCardTests.cs:50`; `MenuTests.cs:45`; `LayoutTests.cs:42`; adding a div, a link or a class; keep (deliberate
  rules)

### CLOCK

1. `MountSessionTests.cs:119-120` Connecting_is_reported_while_it_happens: relies on the connection (100 ms simulator
   latency) not finishing before the next two lines. Rewrite with a signal that holds the connect. likely
2. `TelescopeTests.cs:450-452` Guides_with_a_pulse: a 500 ms pulse, then `IsPulseGuiding.ShouldBeTrue()`. Rewrite
   with a
   longer pulse that is aborted, or several goes. (`SlotManagerTests.cs:75-77` has the same shape with 2 s.) likely
3. `TelescopeTests.cs:560`: the mount stands still, so RA moves with the sky; 0.001 h allows 3.6 s between two reads.
   Use several goes. likely
4. `TelescopeTests.cs:213`: `UTCDate` within 2 s of `DateTime.UtcNow`, one go. Use several goes. likely
5. `MountApiTests.cs:237`: `Thread.Sleep(1000)` before a polled wait. Delete the line. sure
6. `SixMountLoadTests.cs:187`: queue wait under 1 s; an opt-in load test, skipped by default. Keep. sure

### Seen on the way (none of the five categories)

- `SettingsFilePageTests.cs:78-80`: the theory has only the `connected: false` case, so its "import is off while
  connected" branch never runs.
- `SixMountLoadTests.cs:313-326`: with `GS_LOAD_REAL_SLOT6=1` it copies the server's own settings.json from
  ProgramData
  and drives the real mount. It is opt-in and was not run.

## Review of group C tests: duplicate, extra, brittle, hollow, clock

Nothing in the repository was changed. Nothing was built or run: every finding comes from reading, and none was
checked by breaking the code. All 65 files in `C-files.txt` were read in full. Other files under `tests/` were
searched for counterparts of the review-file tests and read only where a candidate turned up.

File names are under `tests/GS.Mounts.LocalServer.Tests/`. A line number is the line meant; the test name follows.

- Hollow (faults); 9; saves 1 (likely)
- Duplicate; 13; saves 17 (11 + 6)
- Extra theory cases; 10; saves 18 (1 + 17)
- Clock; 7; saves 0
- Brittle; 23; saves 0
- **Total**; **62**; saves **36**

### 1. HOLLOW: passes with the behaviour broken

- H1; DriftCardPageTests.cs:130,133
  `An_error_that_no_longer_stands_is_said_as_the_last_measured_and_never_with_a_way_to_turn`; The state has no
  `Advice` and no `BaseTurnArcminutes`, and `DriftFront.razor` draws "keep turning" and "At the mount's base" only
  when they are set; rewrite: set both in the state; saves 0; sure
- H2; PointingModelCardTests.cs:399 `The_polar_tab_has_no_pointing_model_card_while_the_switch_is_off`; It reads
  `tab=polar`, which never draws `pointing-card` (`MountDashboard.razor:127-130` draws it on `tab=points`). Line 400
  (no tab link) is a real check; rewrite: also request `tab=points`; saves 0; likely
- H3; Model3DCoordinateTests.cs:103-104, 120-121, 155-156, 179-180 (`…no_coordinates_and_no_connection_button` and
  three like it); `connect-btn`, `>Disconnect<` and `>Connect<` are produced by nothing the card draws; there is no
  `connect-btn` anywhere in `src`; rewrite: assert the card has no button, or delete the lines; saves 0; sure
- H4; PointingModelCopyTests.cs:268-269 `While_a_copy_waits_the_series_being_copied_has_the_button_to_give_it_up`;
  `pm-copying` and "new syncs so far" occur nowhere in `src`; rewrite or delete the two lines; saves 0; sure
- H5; PointingModelTodoTests.cs:161 `The_status_is_a_list_under_the_model_before_what_is_to_be_done`; No razor file
  produces `class="pm-header"` (only `app.css` has the name); rewrite or delete the line; saves 0; sure
- H6; PulseRateTests.cs:285,292 `The_move_card_lists_degrees_and_setup_has_the_chart`; "(0.5 s)" and "% of sidereal"
  occur nowhere in `src`; rewrite or delete the lines; saves 0; sure
- H7; PointingModelTodoTests.cs:366 `The_cards_gear_turns_it_back_and_drops_the_changes`; It rules out one exact
  attribute string in the source, so the gear can be shut off any other way and it still passes; rewrite on the
  drawn markup; saves 0; likely
- H8; Model3DCameraTests.cs:75 `A_saved_view_shows_its_figures`; `Button(section, "Clear saved
  view").ShouldNotContain("disabled")` passes when there is no such button; rewrite: assert the button is there
  first; saves 0; likely
- H9; PerformanceActionTests.cs:195 `Calling_every_action_many_times_is_safe`; `ValueKind.ShouldNotBe(Undefined)` is
  always true of parsed JSON, so only "no exception in 200 calls" is checked; rewrite (assert a figure) or remove;
  saves 1; likely

### 2. DUPLICATE

- D1; DriftCardPageTests.cs:216 `Every_new_word_is_in_each_language` (de, fr, it, zh); LanguageTests.cs:67
  `Every_text_is_translated_with_its_placeholders`; LanguageTests already requires every English key, non-empty, in
  each of the four; remove 4 rows, keep `""`; saves 4; sure
- D2; DriftAlignTests.cs:1360 `A_mount_that_stops_tracking_while_a_knob_is_turned_ends_the_stage`;
  DriftAlignTests.cs:556 `A_stage_that_fails_leaves_no_error_or_advice_standing_as_the_present_one(false)`; Same
  steps (adjusting, tracking off) and same Failed/ended result, with more asserted; remove; saves 1; sure
- D3; PecFormatTests.cs:668 `Deleting_a_curve_whose_file_is_now_a_newer_one_leaves_the_file`; PecFormatTests.cs:265
  `A_curve_s_own_file_is_left_when_it_has_become_one_that_cannot_be_read`; Both delete a curve whose file has become
  newer and check the file is left; only the spelling of the version differs; remove, or make "ordinary spelling"
  the row kept under E4; saves 1; likely
- D4; PecFormatTests.cs:205 `A_damaged_curve_file_is_logged_and_left_out_and_raises_no_alert`; PecFormatTests.cs:222
  row `{ not json`; The theory row checks left out, no alert, file unchanged; the log line is also checked at :697;
  merge: move the log assert into :222; saves 1; likely
- D5; PPecTests.cs:60 `A_curve_is_not_played_while_the_mounts_own_correction_is_on`; PPecTests.cs:105
  `The_refusal_says_whether_the_mounts_own_correction_is_on_or_being_trained`; Same setup and same `SetPlayback`
  refusal; only the `StartCapture` refusal is extra; merge it into :105; saves 1; sure
- D6; PecStepCountJumpTests.cs:135 `A_step_count_that_starts_again_renews_the_lineage_with_the_PEC_tab_off`;
  PecOutOfStepWordsTests.cs:314 `A_jump_made_with_the_PEC_tab_off_is_the_reason_given_once_the_tab_is_on`; Same
  action (parked, tab off, axis 1 + 500000) and same new lineage; :135 adds `run:` and offset 0; merge those two
  asserts into :314; saves 1; likely
- D7; PecOutOfStepWordsTests.cs:515 row (`PecCard.razor`, `Note`) of
  `Every_page_that_says_a_curve_is_out_of_step_gives_the_reason_it_was_given`; rendered card tests from :193; Those
  draw the card and read the reason; row :516 reads the same file and keeps the "no sentence without a reason"
  check; remove row; saves 1; sure
- D8; PerformanceActionTests.cs:56 `The_five_actions_are_listed_in_order`; PointingModelSwitchTests.cs:76
  `With_the_switch_off_the_actions_are_exactly_the_five_and_the_pointing_action_is_not_implemented`; Both assert
  `SupportedActions` is exactly the five with default settings; remove; saves 1; likely
- D9; PointingModelCardTests.cs:694 `Every_measurement_trusted_condition_has_words_in_every_language`, :717
  `Every_condition_has_words_in_every_language`; PointingModelTodoTests.cs:56 `Every_condition_has_words_and_help` +
  LanguageTests.cs:67; The English keys are checked by the first and the other languages by the second; remove both;
  saves 2; sure
- D10; PointingModelRefusedTests.cs:168
  `A_frame_left_as_it_is_raises_one_alert_at_a_connect_and_is_tried_once(true)`; PointingModelNewerFileTests.cs:58
  `A_mount_with_a_newer_frame_connects_without_a_model_and_the_frame_is_as_it_was`; Same newer frame and connect;
  one alert and no model in both; merge: move count, no-Error and once asserts to :58; saves 1; likely
- D11; SecondReviewTests.cs:175 `A_client_may_change_the_site_where_ASCOM_may_command_the_mount(Shared)`;
  SiteSlotTests.cs:157 `A_client_may_change_latitude_and_elevation_of_its_own_site`; `Shared` is the harness default
  (SessionHarness.cs:142), so this is the latitude half of :157; remove row; saves 1; sure
- D12; ReviewOfSupportAndAlertTests.cs:189
  `The_link_s_fault_clears_once_it_answers_again_and_the_mount_tracks_again`; HealthEndToEndTests.cs:261
  `A_serial_fault_long_after_one_that_stopped_the_mount_is_judged_by_itself(false)`; Its first half is the same:
  tracking, link fault, nudge, unresolved; tracking again, resolved; remove; saves 1; sure
- D13; ReviewOfSupportAndAlertTests.cs:249 `The_tray_tells_of_what_went_wrong_before_it_started`;
  NoticeFileTests.cs:169 `What_went_wrong_as_the_server_started_is_still_told`; Same `fromStart: true` path; the
  other also checks that saved notices are not told; remove; saves 1; likely

Redundant lines, no cases saved:
- Loops over five languages that LanguageTests.cs:67 makes unnecessary (keep the English check):
  PointingModelCardTests.cs:388, 605, 622, 643, 663; Model3DPolarTests.cs:114; DriftCardTests.cs:174.
- PecReviewTests.cs:326-328 is asserted again at PecOutOfStepWordsTests.cs:516 and :425.
- SiteSlotTests.cs:243-244 (elevation limits) is covered by SecondReviewTests.cs:152.

### 3. EXTRA theory cases (same path)

- E2; DriftCardTests.cs:59 `No_stage_is_offered_while_the_last_one_is_still_putting_PHD2_back`; Done and Failed take
  one path; saves 1; likely
- E3; SecondReviewTests.cs:150 `An_elevation_outside_what_both_allow_is_refused(-500)`; -301 is the same comparison
  at its edge; saves 1; sure
- E4; PecFormatTests.cs:262-264 `A_curve_s_own_file_is_left_when_it_has_become_one_that_cannot_be_read`; The four
  spellings are told apart by `FormatSteps.Of`, shared with the theory at :241 which keeps all four; saves 3; likely
- E5; PecFormatTests.cs:342, 357, 416, 435 row `"a"` (four theories); `"A"` tests the same and the case-blind match
  too; saves 4; likely
- E6; PPecTests.cs:251 `A_mount_without_it_offers_nothing("000000")`; `0C6000` (other bits set, not this one)
  catches more; saves 1; likely
- E8; MountPageNoticesTests.cs:83 `…("/mount/1/setup")` of `A_mounts_page_counts_only_what_is_ticked_for_it`; Same
  component and same address test as `/mount/1`; saves 1; likely
- E9; MountPageNoticesTests.cs:93 `Other_pages_count_them_all("/")`; Any address not under `/mount/n` is one path;
  saves 1; likely
- E11; ChartsAndSnapPageTests.cs:106-107 `A_mount_not_connected_offers_only_its_setup(tab=model, tab=stats)`;
  `Shown` gives Main for every tab while not connected; `tab=charts` covers it; saves 2; likely
- E12; ThirdReviewTests.cs:345 `The_usual_voice_speaks_for_none_chosen_or_one_that_has_gone("")`; "" is not
  installed, so it goes where "Removed" goes; saves 1; likely
- E13; DriftCardPageTests.cs:117-119 `An_error_that_no_longer_stands_…` (Settling, Failed, Idle); With no
  `ErrorArcminutes` the readout in `DriftFront.razor` does not look at the phase. Fix H1 first; saves 3; likely

#### Same path, but keep

These repeat a path too, but touch movement, a Stop button, parking or pointing figures, and none is an exact copy, so
removing them is not proposed. They are not counted above.

- DriftCardTests.cs:42-47 `The_buttons_follow_the_phase`: four "running" rows alike (it shows Stop is offered in
  each).
- PointingModelCardTests.cs:112-113 `No_polar_figure_is_given_while_the_model_is_suspect_or_its_position_unconfirmed`.
- MoveRateTests.cs:48 `A_rate_no_mount_can_move_at_is_refused(-1)`, beside 0.
- SettingsLiveTests.cs:177 `The_setup_page_does_not_undo_what_changed_since_it_was_opened`, much like
  SecondReviewTests.cs:228 `Saving_an_old_page_keeps_a_site_and_park_chosen_since` (both keep `Park` under an open
  page).

### 4. CLOCK (CLAUDE.md forbids these)

- C1; ThirdReviewTests.cs:119 `A_move_waiting_its_turn_does_not_start_after_a_stop`; `Task.Delay(300)` then checks
  that nothing started; its own comment says the pause decides nothing; delete the line; sure
- C2; DriftAlignTests.cs:222 and :843 `Closing_the_server_mid_measurement_restores_the_guide_mode`; `Dispose` waits
  only `RestoreTimeout` (3 s here), then the restore is asserted at once; raise the limit to 30 s for this test;
  likely
- C3; SnapTests.cs:105 `A_pause_holds_before_the_next_exposure`; A 1 s exposure races Start to Pause; if it ends
  first there is no "next" to hold before; use a fake `TimeProvider`, or more exposures; likely
- C4; WindowsProcessTableTests.cs:71 `A_program_that_ends_with_the_code_259_has_ended`; The child lives about 3 s
  (`ping -n 4`) and is then asserted still running; have the test end the child itself; likely
- C5; PulseRateTests.cs:199 `A_press_let_go_at_once_sends_one_pulse` (:207-210); `NoMorePulses` at :74-83, used :223
  and :244; A fixed quiet time (500-700 ms) then "no more pulses": a broken repeater passes on a slow machine. This
  is not the pulse timing limit the owner is keeping; wait on the repeating task, then count; likely
- C6; PoleClockPanelTests.cs:44 `The_clock_works_without_a_connected_mount`; `UtcNow - state.Utc` under 5 s is a
  tight upper limit; bracket with times taken before and after; likely
- C7; Waits shorter than the 30 s rule: FourthReviewServerTests.cs:67,72; FifthReviewTests.cs:61,128-129,182,187;
  ThirdReviewTests.cs:103,107; ReviewOfModelAndVoiceTests.cs:258; PPecTests.cs:137; Phd2Tests.cs:149 (20 s); A
  starved machine can exceed them; raise to 30 s or more (the holds at FifthReview:61 and ThirdReview:103 to 60 s or
  more); likely

### 5. BRITTLE

- B1; ReviewOfModelAndVoiceTests.cs:114 `A_change_of_theme_is_told_to_whoever_draws_in_its_colours`; Renaming the
  parameter of `apply` or reindenting `theme.js`; rewrite; sure
- B2; ReviewOfModelAndVoiceTests.cs:282 `The_setup_page_notices_a_connection_made_or_ended_elsewhere`; Calling
  `RefreshConnected` from the page as a method group; rewrite (last line only); likely
- B3; ReviewOfSupportAndAlertTests.cs:316 `Stop_is_translated`; A translator choosing another word; rewrite: assert
  it is not "Stop"; likely
- B4; DriftCardTests.cs:192 `The_polar_topic_also_lights_what_the_drift_card_draws`; Adding a tour step (it counts
  6); rewrite; likely
- B5; PecReviewTests.cs:319 `The_card_asks_before_putting_the_settings_back_and_shows_the_figure_from_before`;
  Renaming the variable `pec` in the razor file; rewrite; sure
- B6; PecReviewTests.cs:332 `Its_messages_point_at_places_that_are_there`; Moving the messages from `PecEngine.cs`
  into resources; rewrite; likely
- B7; PecOutOfStepWordsTests.cs:519 `Every_page_that_says_a_curve_is_out_of_step_gives_the_reason_it_was_given`;
  Renaming a variable in any of the three pages; keep the rule; match the method name only; likely
- B8; PecFormatTests.cs:116 `A_saved_curve_says_its_format`; Writing the JSON without indentation; rewrite: parse
  it; sure
- B9; PointingModelBackTests.cs:176-177 `An_export_is_asked_for_first_and_then_fetched`; Reordering attributes in
  the razor file; rewrite; likely
- B10; PointingModelBackTests.cs:283
  `The_cards_own_save_is_for_the_settings_and_will_not_drop_what_is_typed_for_the_model`; Renaming the field
  `_details`; rewrite; likely
- B11; PointingModelBackTests.cs:306 `Every_box_and_drop_down_has_its_own_help`; Adding a control (it counts 8);
  rewrite: keep "each has help"; sure
- B12; PointingModelBackTests.cs:413 `Every_button_that_changes_the_models_asks_first`; Adding a button that changes
  nothing (counts in source); keep the rule; drop the counts; likely
- B13; PointingModelBackTests.cs:435 `Reset_to_defaults_puts_every_setting_back_and_leaves_the_model_in_use_alone`;
  Rewording the source lines it matches; rewrite; likely
- B14; PointingModelCardTests.cs:364 and :381 (phone line; help button on the back); Reordering or renaming in the
  razor files; rewrite on drawn markup; likely
- B15; PointingModelCopyTests.cs:67, 127, 165-166, 173-174, 272; Reformatting `app.css`; keep those that pin a
  layout rule, matched ignoring spaces; likely
- B16; PointingModelCopyTests.cs:159-163, 238, 248; Rewording razor expressions or the resource sentence; rewrite;
  likely
- B17; PointingModelCopyTests.cs:184
  `The_help_and_getting_started_say_how_the_card_is_laid_out_and_how_to_take_a_series_back`; A translator rewording
  a phrase such as "zunächst zugeklappt"; rewrite: check the key is used; likely
- B18; PointingModelTodoTests.cs:191 `Each_button_on_the_card_has_its_own_help`; Adding a button (it counts 14);
  rewrite: keep helped equals buttons; sure
- B19; PointingModelTodoTests.cs:222, 277, 290-294, 329-344, 434; Reformatting `app.css`; rewrite or match ignoring
  spaces; likely
- B20; PointingModelTodoTests.cs:254, 256, 273, 326-327, 401-404, 432-433; Adding a bullet (`<li` count 9) or
  renaming in source; rewrite; likely
- B21; Model3DPolarTests.cs:127 `The_viewer_has_the_function_the_page_calls`; Renaming a parameter in `model3d.js`;
  rewrite: match the function name; sure
- B22; PoleClockSiteTests.cs:186 `A_mount_whose_site_is_gone_does_not_show_another_as_its_own`; Reformatting one
  `app.css` line; rewrite; sure
- B23; MoveRateTests.cs:190 `The_pages_show_the_rates`; White space between the text and `<input`; rewrite; likely

Brittle by the letter but **keep**, as they pin deliberate wording or layout (not counted above): the exact alert
sentences in PecFormatTests; the log wording at DriftAlignTests.cs:1082; the English sentences at
DriftCardPageTests.cs:72-112 and PointingModelCopyTests.cs:231-236; ReviewOfSupportAndAlertTests.cs:86,149; the Help
page check at PecOutOfStepWordsTests.cs:495; the dial counts at GaugesWindowTests.cs:92.

### Limits on this list

- Theory rows and contained tests were judged by reading the code path, not by running a fault against them.
- Outside the 65 files, counterparts were found by searching, so a repeat with quite different wording could be
  missed.
- The starved GoTo limits and the pulse timing limits were left as the owner decided.
