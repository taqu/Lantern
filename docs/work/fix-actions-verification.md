# Release stabilization verification

## Baseline

The baseline is commit `034dfadaec027ebd77257fde5d17f1522b55cc53` with SDK
`10.0.403` and `VERSION` set to `1.0.3`. The existing `v1.0.3` tag
points to `ccd1c7452adc4321433f466afc54880ead64dcb7`. The untracked
local application data and user work were left in place.

The solution contains the Lantern server, Core, Crawling, Infrastructure, Embedding,
Desktop Protocol, and Desktop Helper projects. `MeilisearchStartupFixture` is an
executable used by integration tests for managed-process fault coverage.

| Suite | Command | Prerequisites and platforms |
| --- | --- | --- |
| Core, Embedding, Desktop Helper, Infrastructure unit and component | `dotnet test Lantern.slnx -c Release --no-build --logger trx` | .NET 10 and checked-in Git LFS fixtures on Windows and Linux. The runsettings select Unit and Component. |
| Meilisearch integration | `dotnet test tests/Lantern.IntegrationTests -c Release --no-build --filter Category=MeilisearchIntegration` | Isolated Meilisearch 1.57.0 and test API key on Windows and Linux. |
| Embedding integration | Same command with `Category=EmbeddingIntegration` | Isolated Meilisearch and the Granite GGUF with LlamaPure, or a compatible live REST embedder. |
| Crawler to public search | Same command with `Category=EndToEnd` | Isolated Meilisearch, local Granite GGUF, native LlamaPure and free port 17703. |
| Browser | Same command with `Category=Browser` | Playwright Chromium on Windows or Linux with its runtime libraries. UX-5 additionally exercises real Meilisearch. |
| Passage relevance evaluation | Same command with `Category=Evaluation` | Synthetic labeled corpus, isolated Meilisearch and the Granite GGUF. |
| Startup and archive validators | `python -B -m unittest discover -s scripts -p 'test_*.py' -v` | Python 3, native startup shell, Windows .NET Framework fixture compiler or Bash. |
| Lantern package smoke | `python -B scripts/smoke_release.py EXTRACTED_PACKAGE` | Native Windows or Linux release, its bundled Meilisearch, optional Granite model and TLS cert, optional Playwright/browser runtime. |
| Desktop Helper package checks | `python scripts/validate_desktop_helper.py --version 1.0.3 --commit COMMIT` | Both self-contained Helper packages, Python 3; platform-native command checks run in CI. |
| Development relevance tools | `scripts/evaluation/evaluate_search.py`, `compare_configurations.py`, `scripts/validate-embeddings.py` | Live indexed corpus with completed relevance judgments for the first two tools. The checked-in dataset has placeholder judgments. The embedding comparison requires the official reference model and Python inference dependencies. |

The GitHub workflows are `CI`, `Meilisearch Integration Tests` (reusable),
`Native Embedding Integration Tests`, and `Release`.

### First baseline results

| Command | Exit | Evidence |
| --- | ---: | --- |
| `dotnet restore Lantern.slnx` | 0 | Windows, 3.1 s. Existing ImageSharp transitive audit warnings. |
| `dotnet build Lantern.slnx -c Release --no-restore` | 0 | Windows, 24.9 s. 25 warnings and zero errors. |
| `dotnet test Lantern.slnx -c Release --no-build --logger trx --results-directory artifacts/actions-baseline` | 1 | Windows, 82.1 s. Infrastructure test assembly reported 759 total, 740 passed, 14 failed, 5 skipped. |
| `python -B -m unittest discover -s scripts -p 'test_*.py' -v` | 0 | Windows, 30 of 30 passed in 20.4 s. |

The first real-service attempt rejected the harness's noncanonical IPv4 allowance
`127.0.0.1/8` before startup. The isolated test harness was corrected to
`127.0.0.1/32` and the authenticated `/version` gate checks v1.57.0.
The default test failures were recorded before this service attempt and do not
depend on it. The raw command, TRX, and diagnostic files are under
`artifacts/actions-baseline*`.

The configuration failures include four opt-in values that differ from the
versioned expectations and two assertions that require explicit storage paths.
The portable launcher resolves omitted storage paths through the deployment
resolver. The HTTP test failures include source configuration enabling document
access, web preview, and anonymous desktop launch tickets.

The Linux baseline built with zero errors and ten warnings. Of 1,441 default
cases, 1,414 passed, 17 failed, and 10 skipped. The extra Linux failures included
a Windows-only path in a cross-platform helper fixture, a TLS peer disconnect
recorded as an empty HTTP request, and one managed-process retry test. Python
passed 30 of 30 on Linux. The Linux baseline service run did not reach authenticated
readiness, so it produced no integration totals.

The Windows baseline ran all explicit categories under the same authenticated
Meilisearch 1.57.0 instance and the real Granite GGUF.

| Category | Total | Passed | Failed | Skipped | Seconds | Exit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Unit and Component across four assemblies | 1,441 | 1,422 | 14 | 5 | 75.8 | 1 |
| MeilisearchIntegration | 56 | 55 | 1 | 0 | 27.2 | 1 |
| EmbeddingIntegration | 8 | 8 | 0 | 0 | 29.3 | 0 |
| EndToEnd | 1 | 0 | 1 | 0 | 261.0 | 1 |
| Browser | 27 | 27 | 0 | 0 | 177.1 | 0 |
| Evaluation | 1 | 1 | 0 | 0 | 6.9 | 0 |

The real Meilisearch failure was an `Updated` assertion against an old fixture
which claimed an indexed state while omitting `LastIndexedAt`, the field used
to identify an existing indexed file. The native end-to-end test used the same
speed query for a graphics paper and a travel-agency presentation. The
presentation actually advertises a travel company and contains no graphics
performance material. Browser execution began while source configuration
corrections were being made. The separate candidate rerun is the definitive
post-change result.

### Hosted baseline

- The current main CI run passed restore/build, formatting, and dependency audit.
  Both unit jobs, the UX-3 job, and the Meilisearch test step failed. The
  authenticated Meilisearch readiness step completed successfully. [GitHub Actions run](https://github.com/taqu/Lantern/actions/runs/48121435654)
- The `v1.0.3` release stopped at `Build and Qualify > Format check`. Every
  package and upload job was skipped, so the run produced no assets. Main's
  subsequent formatting commit is outside the tagged source. [GitHub Actions run](https://github.com/taqu/Lantern/actions/runs/48118660233)

## Corrections

- Restored opt-in defaults for public MCP, document access, web preview,
  anonymous desktop actions, and packaged hybrid search. Existing installations
  keep their own configuration. The storage tests now verify omission of
  machine-specific overrides and the computed portable paths.
- Gave the migration fixture the historical indexing timestamp and registered
  crawler that a real indexed row has. The updated-file outcome and stable
  document identity assertions remain in place.
- Kept the native semantic threshold and used a query relevant to each existing
  fixture. The crawler and HTTP search now share the test registry so the
  production filter sees the same registered crawler in both. The test still
  requires real indexed passages from both documents.
- Fixed two helper fixtures for native paths and TLS behavior. The redirect,
  authentication and byte-for-byte configuration assertions still apply.
- Required real browser, embedding, evaluation, and startup tests for CI and
  release qualification. Both pinned Meilisearch runners check authenticated
  readiness. Release packaging records the shipped Meilisearch version,
  verifies the qualified tag against `VERSION`, and smoke-tests both platforms.
- Added packaged startup, restart, protected-key persistence, and real crawler
  and preview checks to release smoke. The keyword fixture now populates the
  passage index when hybrid configuration routes Keyword Search through that
  index, and HTML checks account for title highlighting. The packaged preview
  fixtures use the existing `lantern-*` index scope of the production role keys.
- Extended archive checks to require the installation documentation and reject
  local databases, index and secret directories, and pending setup state.

## Candidate artifacts and upgrades

The archives are local 1.0.3 candidates from the workspace changes on top of
`034dfadaec027ebd77257fde5d17f1522b55cc53`. They do not correspond to the
existing `v1.0.3` tag. Lantern archives were built with
`scripts/Build-Release.ps1 -SkipTests -SkipModel` and
`bash scripts/Build-Release.sh 1.0.3 SOURCE OUTPUT`. The Helper archives used
`scripts/desktop-helper/Build-Package.ps1` and
`bash scripts/desktop-helper/build-package.sh 1.0.3 SOURCE OUTPUT`.
All four archives and their checksum sidecars passed the package validators.

| Archive | Bytes | SHA-256 |
| --- | ---: | --- |
| `Lantern-1.0.3-win-x64.zip` | 192,111,290 | `dbc69e956bd948b0ba81ac67340eceeed64d55e891943544a43fec8ce57f0a471` |
| `Lantern-1.0.3-linux-x64.tar.gz` | 173,701,752 | `6a188a6256b4927830ca4f386185c0041337e1ee87ab1f428d4be434f56d8ebf` |
| `lantern-desktop-helper-1.0.3-win-x64.zip` | 10,564,032 | `9d5a14d5925056518cecefc67dc5b771f20e5acf2bdd1c1f330f3a3e2a68a35f` |
| `lantern-desktop-helper-1.0.3-linux-x64.tar.gz` | 11,559,274 | `a1500943a12d3daef24194fe43d3e463fa91bd3999544321f3207aa20833edb5` |

In separate Windows and Linux installations, the verified local 1.0.2 build
started through its packaged launcher, indexed a synthetic file through the
production dispatcher, and served that file through search and preview. The
1.0.3 archive was then overlaid in place. Both systems preserved the user
configuration bytes, protected master key bytes, administrator session, and
original document ID. The first new crawl returned the original and newly
indexed files as distinct results. The current-schema upgrade is complemented
by the integration fixture that migrates a database with representative legacy
file and URL state.

The Windows Helper executable passed its `status` command with isolated
configuration. The host's per-user protocol registration was left untouched.
The Linux Helper passed install, registration, status, upgrade, and uninstall
with an isolated home and preserved its configuration.

## Candidate execution

The Windows commands and TRX files are under
`artifacts/actions-baseline-isolated-final/`. Linux uses
`artifacts/actions-linux-candidate-final/` and the final E2E rerun uses
`artifacts/actions-linux-candidate-e2e/`. The release workflow was checked
with actionlint 1.7.7. Local formatting and both Python archive validators
also passed.

`dotnet restore Lantern.slnx` and
`dotnet build Lantern.slnx -c Release --no-restore` returned zero on both
platforms. Windows took 2.5 s and 15.6 s. Linux took 17 s and 76 s.

| Platform and suite | Total | Passed | Failed | Skipped | Seconds |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows Unit and Component | 1,441 | 1,436 | 0 | 5 | 73.6 |
| Linux Unit and Component | 1,441 | 1,431 | 0 | 10 | 104 |
| Windows MeilisearchIntegration | 56 | 56 | 0 | 0 | 26.5 |
| Linux MeilisearchIntegration | 56 | 56 | 0 | 0 | 17 |
| Windows EmbeddingIntegration | 8 | 8 | 0 | 0 | 25.7 |
| Linux EmbeddingIntegration | 8 | 8 | 0 | 0 | 37 |
| Windows EndToEnd | 1 | 1 | 0 | 0 | 264.6 |
| Linux EndToEnd, final rerun | 1 | 1 | 0 | 0 | 246 |
| Windows Browser | 27 | 27 | 0 | 0 | 172.5 |
| Windows Evaluation | 1 | 1 | 0 | 0 | 6.2 |
| Linux Evaluation | 1 | 1 | 0 | 0 | 7 |
| Windows packaged crawler and preview browser | 10 | 10 | 0 | 0 | 159.6 |
| Linux packaged crawler and preview browser | 10 | 10 | 0 | 0 | 169.0 |
| Windows Python startup and archive tests | 30 | 30 | 0 | 0 | 24.2 |
| Linux Python startup and archive tests | 30 | 30 | 0 | 0 | 6 |

Windows skips four POSIX path cases and the Unix permissions case. Linux
skips seven Windows drive/UNC path cases, Windows file identity, the Windows
junction fixture, and DPAPI migration. These cases ran on their applicable platform.

The Linux local native runner needed ICU and OpenMP in its isolated runtime
directory. The unversioned LlamaPure build outputs also needed the package's
versioned ggml library aliases on the loader path. The real-service suites use
the candidate's bundled Meilisearch version and authenticated readiness.
The clean Windows build also surfaced MSB3270 for the AnyCPU test assembly's
x64 LlamaPure reference. Both packages target x64 and passed native inference.
The documented ImageSharp transitive audit findings and existing compiler
warnings remain. Dependency versions were preserved.

Both production smoke commands returned zero. They used
`python -B scripts/smoke_release.py EXTRACTED_PACKAGE --model GGUF --preview-project PROJECT`.
Windows additionally ran the interactive Chromium checks through `--browser`.
Linux used `--cert` and `--cert-key` to exercise its TLS scenarios. Smoke
scenarios included first launch, restart, setup, administration, real crawling,
keyword and hybrid search, preview, startup failures, and degraded behavior
after exhausting Meilisearch restarts. The last packaged preview case verified
a delayed Meilisearch task through to successful indexing on both platforms.

Windows diagnostics are in
`artifacts/actions-candidate-smoke-win-final/`. The Linux summary is in
`artifacts/actions-linux-smoke-verified.log`, with scenario diagnostics under
`artifacts/actions-release-candidate/linux-smoke-final/`.

`python -B scripts/validate-embeddings.py --endpoint TEST_ENDPOINT --no-reference`
returned zero against the packaged Granite endpoint and reported zero
determinism difference. The report is in
`artifacts/actions-embedding-evaluation.json`. The optional comparison against
the separate official reference model was unexecuted. The development ranking
sweep scripts require a corpus with completed relevance judgments. The shipped
placeholder judgments were left in place, and the automated passage
`Evaluation` fixture ran with its labeled corpus.

The modified paths are the four files in `.github/workflows/`,
`config/appsettings.example.json`, `src/Lantern.Web/appsettings.json`,
`docs/INSTALL.md`, `docs/deployment.ja.md`, `docs/testing.md`,
`scripts/smoke_release.py`, `scripts/validate_release.py`,
`scripts/test_validate_release.py`, and these test files.

- `tests/Lantern.DesktopHelper.Tests/ActivationHandlerTests.cs`
- `tests/Lantern.DesktopHelper.Tests/RedeemClientTests.cs`
- `tests/Lantern.IntegrationTests/Configuration/AppSettingsExampleTests.cs`
- `tests/Lantern.IntegrationTests/EmbeddingTestHost.cs`
- `tests/Lantern.IntegrationTests/MultilingualSearchIntegrationTests.cs`
- `tests/Lantern.IntegrationTests/NativeEmbeddingTests.cs`

## Remaining verification and publication

The Linux package exercised its Chromium preview workflows. The UX-3 visual
reference and the standalone interactive search smoke were run on Windows.
The Windows Helper GUI and protocol install/uninstall were unexecuted locally.

No source or tag changes were pushed. No corrected hosted CI run or release
asset upload has taken place. Publication requires a commit containing the
verified corrections and an authorized release tag pointing to that commit.
The existing `v1.0.3` tag remains on its original source.
