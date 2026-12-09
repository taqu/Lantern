# RS-1 browser verification

## Blazor initialization

The original Windows test reproduced with **0.00 CSS px** of drift after 30 switches. Opening Public search changed the visible URL while Blazor's enhanced navigation was still consuming the response. The test reloaded the page in that interval. The first canceled operation in the isolated trace was the original `GET /search`, followed by the first circuit's initializer fetch.

```text
Opening Public search
Navigated: http://127.0.0.1:57874/search
Reloading Public search
Response: 200 GET http://127.0.0.1:57874/search
Response: 200 GET http://127.0.0.1:57874/search
Request: GET http://127.0.0.1:57874/_blazor/initializers
Request failed: GET http://127.0.0.1:57874/search: net::ERR_ABORTED
Request failed: GET http://127.0.0.1:57874/_blazor/initializers: net::ERR_ABORTED
Response: 200 GET http://127.0.0.1:57874/_blazor/initializers
Response: 200 POST http://127.0.0.1:57874/_blazor/negotiate
```

The original hosted run reached negotiation in the same reload window. Its TRX shortened the negotiation URL and three resulting console messages. Five additional runs of the original navigation sequence reproduced the two local cancellations each time. [Original hosted failure](https://github.com/taqu/Lantern/actions/runs/48344277336)

An isolated diagnostic run canceled the in-flight negotiation POST. This reproduced the hosted console message sequence with full text and verified that the error assertion still fails on a negotiation failure. The diagnostic interception existed only in the local reproduction.

```text
Request failed: POST http://127.0.0.1:51922/_blazor/negotiate: net::ERR_ABORTED
Console error: [2026-12-09T16:55:16.775Z] Error: Failed to complete negotiation with the server: TypeError: Failed to fetch
Console error: [2026-12-09T16:55:16.775Z] Error: Failed to start the connection: Error: Failed to complete negotiation with the server: TypeError: Failed to fetch
Console error: [2026-12-09T16:55:16.775Z] Error: Error: Failed to complete negotiation with the server: TypeError: Failed to fetch
```

The corrected test waits for Blazor to finish each enhanced navigation and for the search component's first interactive render and startup interop to finish before reloading. It checks the same search readiness condition after reload. The server trace confirms both circuits completed negotiation, opened a WebSocket, and rendered. The context closes before the test checks collected errors and before the fixture shuts down Kestrel. Diagnostic logs include browser and circuit lifecycle events with URL queries and hub invocation payloads excluded.

The first hosted Windows fix passed all four functional tests and all ten repetitions. The next run passed the four functional tests, then failed repetition 5 with `Request failed: GET http://127.0.0.1:55376/js/search-history.c3hio3fz7p.js: net::ERR_ABORTED`. All nine other repetitions passed. This found a second window after the circuit's initial render but before search-history finished loading. The readiness marker now follows startup interop. [First hosted Windows reports](https://github.com/taqu/Lantern/actions/runs/48352054039/artifacts/16310060941) · [Second hosted Windows reports](https://github.com/taqu/Lantern/actions/runs/48353997011/artifacts/16309132737)

The Ubuntu functional profile exposed an independent reflow defect at a 195 px layout viewport, equivalent to the test's 390 px viewport at 200% zoom. The sign-in heading overflowed the 195 px viewport by 2 px with the Linux system font. The sign-in brand row now wraps when its content cannot fit. The reflow assertion remains in place at every original viewport and zoom. The crawler table keyboard assertion now verifies focus and sends the key through the focused region. [Ubuntu functional failure](https://github.com/taqu/Lantern/actions/runs/48401207213/artifacts/16334520121)

After the search initialization fix, Windows passed all ten repetitions. On Ubuntu, repetition 5 exceeded the 60-second test-host deadline and repetition 8 failed with `Request failed: GET http://127.0.0.1:41161/admin/settings: net::ERR_ABORTED`. The other eight repetitions passed. The test now waits for the enhanced Settings response to finish before opening Public search. The workflow records phase checkpoints outside the TRX so an interrupted test host leaves evidence of the last operation it reached. [Windows repetitions](https://github.com/taqu/Lantern/actions/runs/48401207213/artifacts/16333886156) · [Ubuntu repetitions](https://github.com/taqu/Lantern/actions/runs/48401207213/artifacts/16332314094)

The reflow-fix run passed all four Ubuntu functional checks. Windows passed all ten repetitions. Ubuntu repetitions 2, 5, and 8 timed out. Repetitions 7 and 10 reported an aborted Settings request. This run preceded the Settings response wait and phase checkpoints. [Ubuntu functional results](https://github.com/taqu/Lantern/actions/runs/48402623738/artifacts/16333543898) · [Ubuntu repetitions](https://github.com/taqu/Lantern/actions/runs/48402623738/artifacts/16334791434)

The next run passed both functional suites and the Linux visual comparison. Windows passed all ten repetitions. Ubuntu repetitions 3, 5, 6, 7, 8, and 10 timed out waiting for Playwright's response-finished signal. The phase logs place repetitions 5, 6, and 7 on Settings and repetitions 3, 8, and 10 on Public search. The Public search logs show Blazor had already negotiated and initialized a circuit. The test now synchronizes on Blazor's `enhancednavigationend` event and links it to the expected URL. [Ubuntu repetitions](https://github.com/taqu/Lantern/actions/runs/48404139220/artifacts/16336540602) · [Blazor event dispatch](https://raw.githubusercontent.com/dotnet/aspnetcore/v10.0.0/src/Components/Web.JS/src/Boot.Web.ts)

With the framework event, Ubuntu repetition 4 reported `Request failed: GET http://127.0.0.1:35931/search: net::ERR_ABORTED` after HTTP 200, before reload. The same route completed its enhanced-navigation event, rendered interactively, and passed the theme assertion. Both circuits negotiated successfully, and the other nine repetitions passed. The test records this cancellation separately only if it belongs to the exact successful enhanced GET and the destination passes its readiness and theme checks. Other request failures, Blazor initialization failures, JavaScript exceptions, and browser errors fail the test. [Ubuntu repetition 4](https://github.com/taqu/Lantern/actions/runs/48406056724/artifacts/16335252916)

## Screenshot comparison

The original suite used the same local Windows baselines on every platform where the visual test ran. The hosted Windows `settings-light.png` candidate differed by 9,137 of 1,024,000 pixels (0.892%) under the existing channel threshold of 24. The eight preceding captures differed by 0.141% to 0.417%. All twelve screenshots in the local Windows capture had zero pixels above the channel threshold.

The hosted Settings baseline and candidate both measured 1280 × 800 pixels. The difference image highlights text outlines and small changes in text advance. The sidebar, icons, form outlines, and background edges stayed aligned. The evidence points to host font selection, metrics, or rasterization. The original runs did not record the exact selected font files, so the image comparison cannot distinguish these causes. The result is consistent with drift between Windows machines as well as between operating systems. The unchanged Settings values and static markup rule out the System page's version, runtime, and uptime as contributors to this failure. [Hosted Windows candidate artifact](https://github.com/taqu/Lantern/actions/runs/48338460117/artifacts/16303320931)

The comparison gate now uses the digest-pinned Ubuntu 24.04 Playwright image, Chromium from Playwright 1.49.0, SDK 10.0.403, device scale 1, a 1280 × 800 viewport, `en-US`, and reduced motion. The job records the environment and font matches. Capture awaits page load, interactive search where applicable, deterministic search content, theme state, and font readiness. It masks only the existing variable System fields. The visual test checks all twelve images at the original 0.60% budget and uploads the baseline, candidate, and magenta difference images.

All twelve Linux candidates were inspected against the historical Windows images and pixel differences. Changes ranged from 0.842% to 3.673% and were concentrated in text and the edges of controls sized by their labels. Both themes retained their expected colors, page structure, and content, including the Japanese search hit and the stable System values. The pinned container reported WenQuanYi Zen Hei as the Fontconfig match for `system-ui` and for the Japanese fallback query. The reviewed PNGs are in `ux-3-evidence/linux-baselines`. An independent run of the same container matched all twelve references with zero pixels above the threshold. [Linux capture job](https://github.com/taqu/Lantern/actions/runs/48352054039/job/148476867740) · [Candidate artifact](https://github.com/taqu/Lantern/actions/runs/48352054039/artifacts/16309185380)

## Files and release gate

- `.github/workflows/browser-tests.yml` runs the four UX-3 functional tests on both hosted platforms, runs ten independent repetitions on each, and adds the Linux visual job. The existing Linux live browser suite keeps its isolated Meilisearch job. Functional artifacts upload before the repetition step.
- `ThemeBrowserTests.cs` adds navigation and circuit diagnostics, waits for readiness, separates the test traits, and writes screenshot comparisons.
- `Search.razor` exposes Blazor's interactive render state on the existing search container.
- `Login.razor.css` allows the sign-in brand to wrap when the logo and title do not fit beside each other.
- `Lantern.IntegrationTests.csproj` copies the designated Linux baselines into the test output.
- `ux-3-evidence/linux-baselines/` holds the twelve reviewed Linux reference images.
- `ux-3-verification.md` describes the functional and visual commands and how to review baseline updates.

## Final hosted browser verification

Commit `0699dc9` passed the required browser profiles on GitHub Actions. All functional runs used the offline UX-3 fixture. The existing live browser job also passed with its loopback Meilisearch instance. [Final hosted run](https://github.com/taqu/Lantern/actions/runs/48407481906)

| Profile | Result | Report |
| --- | --- | --- |
| Windows UX-3 functional | 4 passed, 0 failed, 0 skipped | [TRX artifact](https://github.com/taqu/Lantern/actions/runs/48407481906/artifacts/16337070671) |
| Ubuntu UX-3 functional | 4 passed, 0 failed, 0 skipped | [TRX artifact](https://github.com/taqu/Lantern/actions/runs/48407481906/artifacts/16335069523) |
| Windows repetitions | 10 passed, 0 failed, 0 skipped | [TRX and phase logs](https://github.com/taqu/Lantern/actions/runs/48407481906/artifacts/16336931061) |
| Ubuntu repetitions | 10 passed, 0 failed, 0 skipped | [TRX and phase logs](https://github.com/taqu/Lantern/actions/runs/48407481906/artifacts/16337540353) |
| Ubuntu visual reference | 12 screenshots matched with zero pixels above the channel threshold | [Baseline, candidate, and difference images](https://github.com/taqu/Lantern/actions/runs/48407481906/artifacts/16337060488) |
| Ubuntu live browser tests | 20 passed, 0 failed, 0 skipped | [TRX artifact](https://github.com/taqu/Lantern/actions/runs/48407481906/artifacts/16336569507) |

Ubuntu repetitions 7, 8, and 9 logged a Chromium cancellation for the exact enhanced search fetch. Each received a successful response, completed Blazor navigation, passed the interactive readiness and theme assertions, and completed reload. No final repetition failed.

The overall branch CI run still reported failure in the Windows `Test startup and package validators` step. That step runs Python checks in the ordinary CI workflow. [Windows CI job](https://github.com/taqu/Lantern/actions/runs/48407481906/job/148675103666)

The release workflow calls the same browser workflow and waits for it before packaging. The last `v1.0.4` release run used commit `647b628`, which predates these changes. A release run for the verified commit still requires an authorized release tag. [Prior release run](https://github.com/taqu/Lantern/actions/runs/48327915442)
