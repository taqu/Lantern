# UX-3 corrective implementation and verification

The administration links now use consistent 44 px rows and 18 px icons. Public search, administration, and sign-in share a fixed Light / System / Dark selector. Chromium measured a maximum change of **0.00 CSS px** across 30 theme changes on Overview, within the 1 px tolerance. The [corrective specification](fix_ux-3.md) and [original UX-3 requirements](ux-3.md) define the scope.

## Original UX-3 compliance matrix

| Original stage | Audit and corrective result |
| --- | --- |
| UX-3.1 Brand assets | Retained the Lantern symbol, wordmark, amber palette, and locally served favicon assets. Checked the SVG symbol loads in Chromium. |
| UX-3.2 Design tokens and themes | Consolidated theme state and connected Bootstrap and scoped component styles to shared color and typography tokens. Verified persistence, system changes, blocked storage, and enhanced navigation. |
| UX-3.3 Components and icons | Reused the shared theme selector and existing 24 × 24 SVG view boxes. Standardized icon sizing, button geometry, active states, and focus on the affected controls. |
| UX-3.4 Public search | Audited home, results, categories, pagination, suggestions, matching passages, document preview, and empty/error states. Verified public home and mixed-language results in both themes. Ran the existing search UI tests for query modes, categories, pagination, and hybrid outage behavior. |
| UX-3.5 Administration | Audited all eight sidebar destinations, both crawler creation and edit flows, crawler details and schedule, category forms, job details, and sign-in. Verified Overview diagnostics, responsive forms, keyboard-scrollable tables, and the crawler delete confirmation. |
| UX-3.6 Loading, errors, and recovery | Aligned status, error, and toast colors and typography with the theme. Bounded the reconnect dialog to the viewport and added a reduced-motion presentation. Verified error and not-found route reflow. |
| UX-3.7 Browser, documentation, and release | Kept bundled Bootstrap, SVGs, and system fonts. Tested CSS, Blazor, theme script, and logo requests against a real local application server. Added the regression job to the existing workflow. Packaging and release publication were outside the corrective run. |
| UX-3.8 Accessibility and regression | Added browser geometry, system preference, persistence, responsive reflow, real Chromium zoom, contrast, keyboard, and screenshot coverage. Reviewed the 12 comparison baselines. |

## Root causes

- **Administration link styling.** Razor CSS isolation put the layout scope attribute on the surrounding navigation and on the inline SVGs. The anchors emitted by the Blazor `NavLink` child component lacked that scope attribute. The compiled row, hover, and active selectors missed those anchors, leaving the browser and global link styling visible. A scoped descendant selector now reaches them.
- **Theme control visibility and alignment.** The old buttons had equal nominal dimensions and their selected rule changed colors, so source inspection alone did not establish a desktop pixel shift. Their SVGs were inline-sized, the group lacked an explicit column layout, and sidebar-only foreground colors were also applied to the light login surface. On mobile the public navigation's parent click handler toggled the menu for every click inside it, so pressing a theme button hid the whole selector. Fixed grid tracks, block SVGs, surface-aware colors, and removal of that parent handler address these paths.
- **Theme state after navigation.** The inline initialization and the unused external implementation duplicated storage and media-query logic. The inline path could throw if storage was blocked. Browser verification also reproduced Blazor enhanced navigation stripping the client-owned HTML theme attributes when it reconciled server markup. The head script now owns the preference, applies the effective theme before styles load, and restores the document attributes and selected states after reconciliation.
- **Typography and narrow layouts.** Bootstrap defaults and independent component sizes competed with the existing tokens. Footer links used different padding and icon sizes from the main navigation. Several toolbar rows could not wrap, and diagnostic and data views handled narrow widths inconsistently. The shared scale, wrapping toolbars, responsive diagnostic lists, and locally scrolling tables address those cases.

## Design tokens

The declarations live in [app.css](../../src/Lantern.Web/wwwroot/app.css). Bootstrap loads first, followed by Lantern's shared stylesheet and Razor isolation bundle. Dark mode sets the matching Bootstrap color scheme. The navy sidebar keeps its own surface palette in both themes.

| Role | Light | Dark |
| --- | --- | --- |
| Page / surface | `#F7F8FA` / `#FFFFFF` | `#151D27` / `#202B38` |
| Primary / secondary and muted text | `#253140` / `#596575` | `#F2F4F7` / `#AAB6C5` |
| Accent and focus / on-accent text | `#966316` / `#FFFFFF` | `#E9B65C` / `#151D27` |
| Border / control border | `#DDE2E8` / `#818D9B` | `#354252` / `#788797` |
| Hover / selected | `#EEF1F5` / `#FBF2E2` | `#293646` / `#3D362B` |
| Success / warning / error | `#15803D` / `#B45309` / `#B91C1C` | `#22C55E` / `#F59E0B` / `#FCA5A5` |
| Link | `#245DA8` | `#91BCF5` |

Shared type uses 32 / 20 / 17 / 15 / 14 / 13 px for titles, section headings, card headings, body, controls, and secondary text at the default root size. Weights are 400, 500, and 600. Line heights are 1.25 for headings, 1.55 for body text, and 1.4 for controls. The system font stack includes Hiragino Sans, Yu Gothic UI, Meiryo, and Noto Sans CJK JP fallbacks. Technical identifiers use the local monospace stack. Spacing steps are 4, 8, 12, 16, and 32 px. Radii are 3, 6, and 10 px. Theme buttons are 36 × 36 px, standard icons are 18 × 18 px, and sidebar rows have a 44 px minimum height so longer labels can wrap.

## Before and after screenshots

Windows Chromium 131.0.6778.33, Playwright 1.49.0, 1280 × 800 CSS px, device scale 1, `en-US`, reduced motion. The offline fixture returns a deterministic mixed-language search hit and an unavailable search engine. Screenshots mask version, uptime, and runtime values.

| Page | Before | After, reviewed baselines |
| --- | --- | --- |
| Public search | [Light](ux-3-evidence/before/search-light.png) · [Dark](ux-3-evidence/before/search-dark.png) | [Light](ux-3-evidence/after/search-light.png) · [Dark](ux-3-evidence/after/search-dark.png) |
| Search results | [Light](ux-3-evidence/before/results-light.png) · [Dark](ux-3-evidence/before/results-dark.png) | [Light](ux-3-evidence/after/results-light.png) · [Dark](ux-3-evidence/after/results-dark.png) |
| Overview | [Light](ux-3-evidence/before/overview-light.png) · [Dark](ux-3-evidence/before/overview-dark.png) | [Light](ux-3-evidence/after/overview-light.png) · [Dark](ux-3-evidence/after/overview-dark.png) |
| Crawlers | [Light](ux-3-evidence/before/crawlers-light.png) · [Dark](ux-3-evidence/before/crawlers-dark.png) | [Light](ux-3-evidence/after/crawlers-light.png) · [Dark](ux-3-evidence/after/crawlers-dark.png) |
| Settings | [Light](ux-3-evidence/before/settings-light.png) · [Dark](ux-3-evidence/before/settings-dark.png) | [Light](ux-3-evidence/after/settings-light.png) · [Dark](ux-3-evidence/after/settings-dark.png) |
| System Status | [Light](ux-3-evidence/before/system-light.png) · [Dark](ux-3-evidence/before/system-dark.png) | [Light](ux-3-evidence/after/system-light.png) · [Dark](ux-3-evidence/after/system-dark.png) |

## Measured geometry

The regression takes a Light baseline on Overview at 1280 × 800 and compares every element's `getBoundingClientRect()` after two animation frames per change. It compares each System, Dark, and returning Light state to the initial Light baseline for all ten cycles. Coordinates below are rounded to two decimals and given as `(x, y, width, height)` in CSS pixels.

| Component | Initial Light | Dark and final Light | Max drift |
| --- | --- | --- | ---: |
| Sidebar | (0, 0, 224, 800) | (0, 0, 224, 800) | 0.00 |
| Navigation rows | (8, 84.39–420.39, 191, 44) | (8, 84.39–420.39, 191, 44) | 0.00 |
| Navigation icons | (19, 97.39–433.39, 18, 18) | (19, 97.39–433.39, 18, 18) | 0.00 |
| Theme selector | (16, 646, 126, 46) | (16, 646, 126, 46) | 0.00 |
| Theme buttons | (21 / 61 / 101, 651, 36, 36) | (21 / 61 / 101, 651, 36, 36) | 0.00 |
| Theme icons | (30 / 70 / 110, 660, 18, 18) | (30 / 70 / 110, 660, 18, 18) | 0.00 |
| Sidebar footer | (0, 633, 207, 167) | (0, 633, 207, 167) | 0.00 |
| Footer actions | (8, 700 / 744, 191, 44) | (8, 700 / 744, 191, 44) | 0.00 |
| Main content | (224, 0, 960, 691.78) | (224, 0, 960, 691.78) | 0.00 |
| Page title | (256, 32, 896, 40) | (256, 32, 896, 40) | 0.00 |

## Verification results

The local Debug run passed all 26 selected tests, including the five UX-3 browser tests and the existing Search UI and Administration HTTP tests. All five browser tests also passed in Release, matching the build configuration used by CI.

- **Theme behavior.** All 30 transitions passed the 1 px threshold. System followed emulated light and dark operating-system preferences. Explicit selections survived changes to the OS preference. Dark persisted through enhanced navigation, public search, and reload. Blocked storage preserved theme controls for the document lifetime with System as the default after reload. Required static assets loaded and the navigation scenario recorded no browser errors.
- **Responsive layout.** The route matrix passed at 1920 × 1080, 1440 × 900, 1280 × 720, 1024 × 768, 768 × 1024, and 390 × 844, plus the reduced CSS viewports corresponding to 125%, 150%, and 200% zoom. A separate test changed actual Chromium tab zoom to 100%, 125%, 150%, and 200% on Overview, Settings, and public results. It verified the effective device pixel ratio and absence of document overflow. The short sidebar kept its footer below the navigation. The populated Crawlers table scrolled by keyboard at 390 px, and its delete confirmation stayed within the viewport.
- **Accessibility.** Automated checks verified accessible theme button names, a single pressed button, keyboard focus retention, visible focus, keyboard activation with Space and Enter, mobile navigation, and contrast for affected controls. Theme icon contrast measured at least 4.62:1 in the sign-in checks. Sign-in labels and submit text measured at least 5.13:1. Sampled sidebar text measured at least 7.21:1. The screenshot review included mixed English and Japanese text.
- **Visual regression.** All 12 comparisons passed. The test counts pixels that differ by more than 24 in any RGB channel and permits at most 0.6% of pixels to differ. This allows small rasterization differences while still detecting substantial changes. The checked-in after images are the reviewed references. Normal and CI runs save their actual images separately.

## Modified files

| Area | Files |
| --- | --- |
| Theme lifecycle and tokens | `Components/App.razor`, `wwwroot/js/theme.js`, `wwwroot/app.css` |
| Shared layouts and selector | `AdminLayout.razor[.css]`, `MainLayout.razor[.css]`, `NavMenu.razor[.css]`, `ThemeToggle.razor[.css]`, `ReconnectModal.razor.css` |
| Administration views | `Status.razor`, `Settings.razor`, `CategoryList.razor`, `CrawlerList.razor`, `CrawlerDetails.razor`, `Jobs.razor`, `JobDetails.razor`, `McpIntegration.razor[.css]` |
| Public, account, and recovery styles | `About.razor.css`, `Search.razor.css`, `Login.razor.css`, `Denied.razor.css`, `Error.razor.css`, `NotFound.razor.css`, `DocumentPreviewPanel.razor.css`, `MatchingPassageList.razor.css` |
| Tests and CI | `ThemeBrowserTests.cs`, `SearchUiTests.cs`, `Lantern.IntegrationTests.csproj`, `.github/workflows/ci.yml` |
| Evidence | This report and the `ux-3-evidence` screenshots |

## Baseline maintenance

Run the functional suite on Windows or Linux with the repository's Playwright Chromium build:

```powershell
dotnet build tests/Lantern.IntegrationTests
./tests/Lantern.IntegrationTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test tests/Lantern.IntegrationTests --no-build --filter 'Feature=UX3&Category=Browser'
```

Run pixel comparisons in the Ubuntu 24.04 Playwright container pinned in [Browser Tests](../../.github/workflows/browser-tests.yml). The image fixes Chromium and its rendering libraries and fonts. The job also pins the .NET SDK. Inside that environment, run:

```bash
export LANTERN_UX3_VISUAL_ARTIFACTS="$PWD/artifacts/ux3-visual"
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Feature=UX3&Category=VisualRegression'
```

The visual job always compares candidates against the approved Linux baselines and uploads the reference, candidate, and difference images. Magenta marks pixels with a channel difference greater than 24. For an intentional design change, review the three images and copy each approved candidate to `ux-3-evidence/linux-baselines`. Rebuild and rerun the visual profile to verify the update. The screenshots under `ux-3-evidence/after` document the original Windows review.

## Remaining verification limits

The original browser evidence above is from local Windows Chromium. The responsive matrix uses an offline fixture. Live Meilisearch, populated MCP credential states, and an induced reconnect were outside that browser run. The targeted accessibility checks cover the affected components and provide partial WCAG 2.2 AA evidence. Full conformance and assistive technology testing remain outside this report.
