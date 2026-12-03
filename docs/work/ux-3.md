# Lantern UX-3 — Product Branding and Visual Identity

## 1. Objective

Establish a cohesive and recognizable product identity for Lantern by replacing the remaining default Blazor branding, styling, icons, and layout conventions.

Lantern must look and behave like an independent, professionally designed local search engine rather than a generic Blazor template application.

Introduce a maintainable visual design system shared across the search interface, administration interface, authentication pages, browser identity, application icons, and documentation.

This phase focuses exclusively on product presentation, usability, accessibility, and visual consistency.

Preserve all existing search algorithms, relevance settings, indexing behavior, authentication mechanisms, document access restrictions, and deployment architecture.

If branding has already been partially implemented, inspect and validate the existing work before introducing changes. Complete missing functionality rather than creating a competing design system.

## 2. Product Identity

Use the following product identity as the design baseline:

| Property | Value |
|---|---|
| Product name | Lantern |
| Tagline | Illuminate your knowledge. |
| Symbol | A simplified lantern containing a light or flame |
| Primary brand color | Amber |
| Supporting colors | Deep Navy and Slate |
| Personality | Minimal, reliable, professional, calm |
| Primary audience | Engineers, researchers, and technical knowledge workers |
| Design concept | Discover useful knowledge within a large collection of information |

The visual identity should communicate the idea of illuminating information and discovering knowledge.

Lantern should resemble a professional technical search product rather than a consumer-oriented AI chatbot or marketing website.

Google Search may be used as a reference for search simplicity and visual hierarchy, but its branding and visual identity must not be copied.

Avoid:

- Generic AI-themed gradients.
- Excessive decoration.
- Large promotional banners.
- Unnecessary animations.
- Excessive use of brand colors.
- Generic Blazor template styling.
- Inconsistent icon styles.

## 3. Inspect the Existing Implementation

Before making changes, inspect:

- Application layouts.
- Search home page.
- Search results page.
- Search result components.
- Administration layouts.
- Administration login page.
- Navigation components.
- Shared Razor components.
- Existing CSS architecture.
- CSS isolation files.
- Bootstrap dependencies.
- Existing theme support.
- Existing icon assets.
- Favicon files.
- Application metadata.
- Blazor loading indicators.
- Blazor reconnect interface.
- Blazor error interface.
- Document Access API presentation.
- English and Japanese localization.
- README files.
- MkDocs configuration.
- Release packaging.
- Existing browser and release smoke tests.

Identify all remaining default Blazor visual elements.

Record representative screenshots of the current application before implementation.

Determine which existing components can be reused without unnecessary rewriting.

Preserve functional behavior throughout the branding work.

## 4. Implementation Stages

Complete UX-3 through the following stages:

| Stage | Purpose |
|---|---|
| UX-3.1 | Brand assets and product identity |
| UX-3.2 | Design tokens and theme architecture |
| UX-3.3 | Shared components and icon system |
| UX-3.4 | Search interface refinement |
| UX-3.5 | Administration interface refinement |
| UX-3.6 | Loading, error, and recovery states |
| UX-3.7 | Documentation and release integration |
| UX-3.8 | Accessibility and regression verification |

Keep each stage independently reviewable.

Avoid unrelated architectural refactoring.

# UX-3.1 — Brand Assets and Product Identity

## 5. Create Original Lantern Brand Assets

Create an original, scalable Lantern symbol.

The symbol should depict a simplified lantern containing a light or flame.

Design requirements:

- Recognizable at small sizes.
- Clear and distinctive silhouette.
- Minimal geometric complexity.
- Appropriate visual weight.
- Consistent proportions.
- Suitable for light and dark backgrounds.
- Suitable for browser favicons.
- Suitable for Windows application icons.
- Suitable for documentation.
- No reliance on external image services.
- No unlicensed third-party graphics.

The primary brand assets must use SVG.

Do not embed raster images inside primary SVG logos.

Avoid unnecessary gradients, filters, and complex SVG effects.

The logo must remain recognizable at approximately 16, 24, 32, and 64 pixels.

Create simplified small-size variants where necessary.

## 6. Required Brand Assets

Provide the following assets:

- Lantern symbol.
- Lantern horizontal wordmark.
- Light-background logo variant.
- Dark-background logo variant.
- Monochrome symbol.
- SVG favicon.
- Multi-resolution ICO favicon.
- Windows application icon.

A suggested directory structure is:

```text
src/Lantern.Web/
    wwwroot/
        branding/
            lantern-symbol.svg
            lantern-symbol-monochrome.svg
            lantern-logo-light.svg
            lantern-logo-dark.svg
            favicon.svg
            favicon.ico
            lantern.ico
```

Adapt filenames and locations to existing repository conventions.

ICO files should contain appropriate resolutions, including:

- 16 × 16
- 32 × 32
- 48 × 48
- 64 × 64
- 128 × 128
- 256 × 256

Use a single canonical brand design.

Do not create visually inconsistent logo variants for different application areas.

Include a short description of the logo design rationale in the implementation report.

## 7. Brand Asset Maintenance

Document:

- Canonical source asset locations.
- Logo variants.
- Color usage.
- Minimum recommended display sizes.
- Recommended padding.
- Favicon generation procedure.
- ICO generation procedure.

If asset generation requires a development utility, keep the utility reproducible.

Do not introduce an additional runtime dependency solely for generating application icons.

# UX-3.2 — Design Tokens and Theme Architecture

## 8. Brand Color Palette

Use the following initial brand palette:

| Color | Value |
|---|---|
| Lantern Amber | #E9B65C |
| Deep Amber | #B37C25 |
| Accessible Light Accent | #966316 |
| Deep Navy | #151D27 |
| Slate | #253140 |
| Paper | #F7F8FA |
| Mist | #AAB6C5 |

Use Amber as a restrained brand accent.

Appropriate accent usage includes:

- Lantern logo.
- Selected search mode.
- Active navigation indicators.
- Selected controls.
- Focus indicators.
- Important brand elements.

Do not use Amber as the dominant color for every button, heading, link, or background.

Keep brand colors separate from semantic status colors.

Success, warning, error, and informational states must retain distinct and accessible representations.

## 9. Light and Dark Theme Tokens

Use the following initial theme values:

| Token | Light Theme | Dark Theme |
|---|---|---|
| Background | #F7F8FA | #151D27 |
| Surface | #FFFFFF | #202B38 |
| Primary text | #253140 | #F2F4F7 |
| Secondary text | #596575 | #AAB6C5 |
| Accent | #966316 | #E9B65C |
| Link | #245DA8 | #91BCF5 |
| Border | #DDE2E8 | #354252 |
| Hover | #EEF1F5 | #293646 |

These values are initial design targets.

Adjust individual shades where necessary to satisfy accessibility and contrast requirements.

Do not treat the initial palette as more important than readability.

## 10. Centralized CSS Design Tokens

Introduce or extend a centralized CSS design token system.

Use CSS custom properties for:

- Brand colors.
- Background colors.
- Surface colors.
- Primary text.
- Secondary text.
- Muted text.
- Link colors.
- Visited link colors, where applicable.
- Border colors.
- Hover states.
- Selected states.
- Disabled states.
- Status colors.
- Focus indicators.
- Typography.
- Font sizes.
- Font weights.
- Line heights.
- Spacing.
- Border radii.
- Shadows.
- Layout dimensions.

The following CSS illustrates the intended structure:

```css
:root {
    color-scheme: light;

    --lantern-brand: #E9B65C;
    --lantern-accent: #966316;

    --lantern-background: #F7F8FA;
    --lantern-surface: #FFFFFF;

    --lantern-text: #253140;
    --lantern-text-secondary: #596575;

    --lantern-link: #245DA8;
    --lantern-border: #DDE2E8;
    --lantern-hover: #EEF1F5;

    --lantern-radius-sm: 4px;
    --lantern-radius-md: 8px;
    --lantern-radius-lg: 12px;
}

[data-theme="dark"] {
    color-scheme: dark;

    --lantern-accent: #E9B65C;

    --lantern-background: #151D27;
    --lantern-surface: #202B38;

    --lantern-text: #F2F4F7;
    --lantern-text-secondary: #AAB6C5;

    --lantern-link: #91BCF5;
    --lantern-border: #354252;
    --lantern-hover: #293646;
}
```

This implementation is illustrative.

Reuse the existing CSS organization and naming conventions wherever practical.

Avoid duplicating hardcoded color values across Razor components.

## 11. CSS Architecture

Organize styles according to responsibility.

A potential structure is:

```text
wwwroot/
    css/
        tokens.css
        base.css
        components.css
        search.css
        admin.css
        themes.css
```

Component-specific CSS isolation may continue to be used where appropriate.

Requirements:

- Keep shared design tokens centralized.
- Keep layout rules separate from business logic.
- Avoid excessive selector specificity.
- Avoid unnecessary `!important` declarations.
- Avoid duplicated theme definitions.
- Avoid introducing a large CSS framework solely for branding.
- Preserve existing Bootstrap functionality where required.

Do not remove Bootstrap or other existing presentation dependencies until their usage has been inspected.

Remove obsolete template styles only when they are no longer required.

## 12. Theme Preferences

Support the following theme preferences:

- System
- Light
- Dark

Use System as the default unless an existing user preference is available.

System mode must follow the operating system's color preference.

Persist the selected preference locally in the browser.

Theme switching must:

- Work without administrator authentication.
- Work across search pages.
- Work across administration pages.
- Work on authentication pages.
- Survive page refreshes.
- Survive application navigation.
- React to operating system theme changes when System mode is selected.
- Avoid unnecessary server requests.
- Work without cookies where practical.
- Avoid an incorrect-theme flash during initial rendering.

Use one shared theme implementation.

Apply the initial effective theme before the main UI is rendered where possible.

Account for Blazor prerendering and interactive rendering lifecycle behavior.

Do not access browser-only APIs during server prerendering without appropriate safeguards.

If browser storage is unavailable, gracefully fall back to the system theme.

Do not make theme preferences dependent on administrator credentials or the availability of Meilisearch.

## 13. Typography

Use professional, readable typography suitable for English and Japanese technical documentation.

Prefer locally available system fonts.

An illustrative font stack is:

```css
--lantern-font-family:
    "Segoe UI",
    "Noto Sans",
    "Hiragino Kaku Gothic ProN",
    "Meiryo",
    system-ui,
    sans-serif;
```

Provide an appropriate monospace font stack for:

- Logs.
- Source code.
- Technical identifiers.
- Diagnostic values.
- Configuration examples.

Requirements:

- Support Japanese and English.
- Support mixed-language passages.
- Preserve Unicode characters.
- Maintain readable line spacing.
- Avoid excessively small secondary text.
- Avoid fixed-height text containers that clip Japanese characters.
- Support long technical identifiers.
- Support long filenames and filesystem paths.

Do not require external font downloads.

# UX-3.3 — Shared Components and Icon System

## 14. Introduce a Unified Icon System

Use a consistent SVG-based icon system.

Prefer an existing compatible icon library if Lantern already uses one.

Otherwise, locally bundled Lucide icons are an acceptable choice.

Include appropriate icons for:

| Function | Suggested icon |
|---|---|
| Search | Search |
| Hybrid Search | Layers |
| Administration | Settings |
| Overview | LayoutDashboard |
| Filesystem crawler | FolderOpen |
| Web crawler | Globe |
| Indexing | Database |
| Indexing jobs | ListChecks |
| Document | FileText |
| PDF | FileText |
| Presentation | Presentation |
| Spreadsheet | Table |
| Source code | Code |
| Download | Download |
| Copy path | Copy |
| Copy directory | Folder |
| External link | ExternalLink |
| Logs | Terminal |
| Refresh | RefreshCw |
| Service status | Activity |
| Light theme | Sun |
| Dark theme | Moon |
| System theme | Monitor |
| Help | CircleHelp |
| MCP integration | Plug |

Icon names are illustrative and must be adapted to the selected library.

Requirements:

- Consistent stroke widths.
- Consistent alignment.
- Consistent visual weight.
- Consistent sizing.
- Accessible icon-only actions.
- Theme-aware colors.
- No external CDN dependency.
- Required third-party license notices.

Do not mix unrelated icon families unnecessarily.

Do not use emoji as ordinary interface icons.

## 15. Shared Branding Components

Introduce or reuse shared presentation components.

Potential components include:

```text
LanternLogo
LanternIcon
ThemeToggle
SearchHeader
StatusIndicator
EmptyState
LoadingIndicator
```

These names are illustrative.

Follow existing Razor component conventions.

Shared components should:

- Have clear responsibilities.
- Be reusable across search and administration layouts.
- Support all themes.
- Support localization.
- Remain independent of indexing and search business logic.

Do not overengineer the presentation architecture.

Do not introduce redundant abstractions where an existing component already satisfies the requirement.

# UX-3.4 — Search Interface Refinement

## 16. Search Home Page

Redesign the search home page using the Lantern product identity.

The primary content should consist of:

1. Lantern logo.
2. Product name.
3. Product tagline.
4. Prominent search input.
5. Keyword and Hybrid search mode selector.
6. Existing category controls, where applicable.

Keep secondary navigation unobtrusive.

Administration, theme selection, and optional integration links should remain discoverable without competing with the search input.

The page must communicate that searching is the primary action.

Avoid:

- Dashboard statistics.
- Large introductory paragraphs.
- Unnecessary cards.
- Promotional sections.
- Generic template welcome messages.
- Large navigation sidebars.
- Decorative illustrations unrelated to search.

Preserve:

- Search form submission.
- Enter-key behavior.
- Existing autofocus behavior.
- Search query handling.
- Search mode selection.
- Search availability detection.
- Existing category semantics.

Do not introduce changes to search request construction as part of the visual redesign.

## 17. Search Results Header

Create a compact branded search header.

Include:

- Small Lantern symbol or wordmark.
- Search input.
- Keyword and Hybrid mode selector.
- Existing category controls.
- Existing theme controls.
- Appropriate secondary navigation.

Clicking the Lantern logo should navigate to the search home page using existing navigation conventions.

Preserve the selected search mode and current query according to the established application behavior.

The search mode selector must remain available after executing a search.

Do not reintroduce the previous regression where Keyword and Hybrid options disappeared on the search results page.

## 18. Search Result Presentation

Refine existing search result components rather than replacing search functionality.

Use the following visual hierarchy:

1. Source information.
2. Document title.
3. Original source path or URL.
4. Query-aware snippet.
5. Source location and document metadata.
6. Compact document actions.

The document title must remain the primary visual element.

Use readable link colors for actionable titles.

Preserve existing plain-text behavior for documents that are not permitted to be opened.

Avoid making unavailable documents appear actionable.

Use whitespace to separate search results.

Prefer a restrained layout over heavily bordered cards.

Keep result widths readable on wide desktop displays.

Do not unnecessarily stretch long text across the entire viewport.

## 19. Preserve UX-1

Preserve all query-aware snippet and highlighting behavior implemented in UX-1.

Requirements:

- Matching terms remain highlighted in bold.
- Highlighted titles remain readable.
- Representative semantic passages remain visible.
- Source location information remains associated with the correct passage.
- Semantic results do not contain fabricated keyword highlighting.
- Indexed content remains safely encoded.

Do not replace structured snippet rendering with raw HTML.

Do not introduce XSS vulnerabilities while redesigning search result components.

Do not change representative chunk selection for aesthetic reasons.

## 20. Preserve UX-2

Preserve Hybrid Search relevance behavior implemented in UX-2.

Do not modify:

- Semantic ratio.
- Ranking score threshold.
- Embedder distribution.
- Embedding model.
- Pooling behavior.
- Query embedding generation.
- Document embedding generation.
- Ranking rules.
- Search candidate selection.

Do not expose ranking scores in the normal user interface.

Do not alter search results to make the redesigned interface appear more visually attractive.

## 21. Document Actions

Preserve existing document actions, including:

- Document title links.
- Inline viewing, where implemented and permitted.
- Download.
- Copy Path.
- Copy Dir.
- Copy URL.
- External web links.

Use compact icon-and-text actions or accessible icon buttons.

Avoid unnecessarily large buttons on each search result.

Maintain clear distinctions between:

- Opening a document.
- Downloading a document.
- Copying the original filesystem path.
- Copying the original directory path.
- Opening an external web page.

Preserve existing success and failure feedback.

Do not modify document authorization policies.

Do not assume that a document is accessible merely because it appears in search results.

## 22. Search Result Metadata

Display existing metadata consistently.

Examples include:

```text
PDF · Page 12
PPTX · Slide 9
XLSX · Sheet: Rendering
HLSL · Lines 128–146
```

Only display source location information when it is reliably available.

Do not derive page numbers or slide numbers from chunk indexes.

Do not introduce fabricated metadata.

Keep secondary metadata visually subordinate to the title and snippet.

## 23. Empty Search Results

Introduce a branded and concise empty-result state.

The empty-result state should:

- Clearly indicate that no matching documents were found.
- Preserve the current search query.
- Preserve the current search mode.
- Preserve category and filter controls.
- Allow users to immediately modify the query.

Do not treat zero-result Hybrid Search responses as errors.

Do not automatically weaken relevance thresholds or switch to Keyword Search to avoid displaying an empty page.

# UX-3.5 — Administration Interface Refinement

## 24. Administration Layout

Replace the remaining default Blazor administration layout styling.

Use a professional administrative interface consisting of:

- Lantern symbol or wordmark.
- Consistent navigation sidebar.
- Clear active navigation state.
- Consistent navigation icons.
- Main content area.
- Shared page headings.
- Shared form styling.
- Shared table styling.
- Shared service status indicators.

Use Deep Navy and Slate as the primary administration navigation colors.

Use restrained Amber accents for active navigation and brand elements.

Avoid the default Blazor gradient sidebar.

Preserve all existing administration routes and features.

Do not remove or reorganize administrative functionality unnecessarily.

## 25. Administration Navigation

Inspect all existing administration routes before modifying navigation.

Use the actual available application features.

Potential navigation sections include:

- Overview.
- Crawlers.
- Indexing Jobs.
- Search Engine.
- Embedding.
- Settings.
- Logs.
- MCP Integration, if implemented.

Do not create navigation items for features that do not exist.

Preserve existing route authorization.

Ensure the active navigation state remains correct after:

- Direct URL navigation.
- Browser refresh.
- Browser back and forward navigation.
- Navigation to nested administration routes.

Support responsive navigation for smaller browser windows.

## 26. Administration Overview

Refine existing overview and status components.

Use actual application data.

Preserve existing information such as:

- Indexed document count.
- Indexed chunk count.
- Crawler status.
- Indexing job status.
- Meilisearch health.
- Embedding server health.
- Scheduler status.
- Existing system diagnostics.

Do not introduce fabricated statistics.

Do not create a new dashboard backend solely for branding purposes.

Prefer clear service status presentation over decorative charts.

Use consistent visual indicators for:

- Operational.
- Starting.
- Unavailable.
- Failed.
- Disabled.
- Unknown.

Status indicators must include understandable text and must not rely on color alone.

## 27. Administration Forms and Tables

Apply consistent styling to existing:

- Text inputs.
- Password inputs.
- Numeric inputs.
- Select controls.
- Checkboxes.
- Radio controls.
- Validation messages.
- Buttons.
- Tables.
- Pagination.
- Dialogs.
- Notifications.

Preserve form functionality and validation.

Do not modify:

- Configuration serialization.
- Administrative business rules.
- Authentication requirements.
- Antiforgery validation.
- Crawler scheduling behavior.
- Indexing operations.

Dangerous actions such as deleting documents or rebuilding indexes must remain distinguishable from ordinary actions.

Do not weaken existing confirmation requirements.

## 28. Administration Login Page

Replace generic template login styling with a branded Lantern authentication interface.

Include:

- Lantern logo.
- Clear administration heading.
- Existing authentication fields.
- Existing submit action.
- Existing validation messages.
- Existing authentication error feedback.
- Shared theme support.

Keep the login interface focused and minimal.

Preserve:

- Authentication cookies.
- Antiforgery protection.
- Session behavior.
- Redirect behavior.
- Administrator authorization.
- Existing HTTP and HTTPS deployment policies.

Do not introduce changes to authentication architecture.

Verify that the login page works correctly in Production.

Do not force ASPNETCORE_ENVIRONMENT=Development.

# UX-3.6 — Loading, Error, and Recovery States

## 29. Loading Indicators

Review existing loading indicators and progress states.

Replace remaining generic Blazor template presentation with consistent Lantern styling.

Cover applicable states such as:

- Initial application loading.
- Search execution.
- Administration page loading.
- Crawler operations.
- Indexing operations.
- Service initialization.

Use subtle brand accents.

Do not introduce artificial delays.

Do not add loading animations that unnecessarily interfere with keyboard input or accessibility.

Preserve existing cancellation and progress reporting.

## 30. Blazor Reconnect Interface

Review the existing Blazor interactive server reconnect interface.

Apply Lantern styling while preserving the framework's reconnect behavior.

Maintain:

- Connection interruption notification.
- Reconnection progress.
- Existing retry behavior.
- Reload actions where applicable.
- Recovery instructions.

Inspect the actual installed ASP.NET Core and Blazor version before modifying framework-specific reconnect components.

Do not break framework-required element identifiers, state transitions, or JavaScript hooks.

Test an actual connection interruption and recovery scenario.

## 31. Error Presentation

Replace remaining generic error presentation with branded and actionable error states.

Review:

- Application error interface.
- Blazor error bar.
- Not Found page.
- Access Denied page.
- Search service unavailable state.
- Embedding server unavailable state.
- Failed document access.
- Failed administration operations.

Requirements:

- Preserve existing error reporting.
- Preserve existing retry and recovery actions.
- Clearly communicate the failure.
- Avoid exposing sensitive internal implementation details.
- Avoid displaying raw exception stack traces to ordinary users in Production.

Do not hide errors merely to make the interface appear cleaner.

Do not suppress diagnostic logging.

Use existing localization resources for new error messages.

# UX-3.7 — Browser, Documentation, and Release Integration

## 32. Browser Identity

Replace default Blazor browser identity assets.

Update:

- SVG favicon.
- ICO favicon.
- Browser page titles.
- Existing application metadata.
- Existing theme-color metadata, where appropriate.

Use meaningful page titles.

Examples:

```text
Lantern
Light Probe — Lantern
Administration — Lantern
Crawlers — Lantern
Settings — Lantern
```

Localize applicable page titles.

Safely handle user-supplied query text.

Avoid unnecessarily long browser titles.

Do not hardcode development URLs or hostnames into branding assets.

Ensure branding assets resolve correctly behind supported reverse proxy and PathBase configurations.

Remove obsolete favicon files only when they are no longer referenced.

## 33. Windows Application Identity

Apply the Lantern icon to the primary Windows executable where supported by the existing .NET publishing configuration.

Inspect the actual application project and release publishing settings.

Use the existing .NET application icon configuration mechanism where appropriate.

Verify the generated executable icon in the published Windows release package.

Do not modify unrelated executables, including bundled Meilisearch binaries or third-party tools.

If existing installers or shortcuts support application icons, update them consistently.

Do not introduce a new installer architecture solely for branding.

For Linux, preserve appropriate existing executable and desktop integration behavior.

Do not require desktop entry creation unless the current installation mechanism already supports it.

## 34. Offline Operation

Lantern is intended for local and on-premises operation.

All required branding assets must be available locally.

Do not introduce runtime dependencies on:

- External font services.
- Icon CDNs.
- External CSS frameworks.
- Remote JavaScript frameworks.
- Remote logo images.
- Analytics services.
- Tracking services.
- External theme services.

Bundle all required assets with Lantern.

Preserve applicable third-party license notices.

Verify that search and administration interfaces remain correctly styled when external network access is unavailable.

Do not treat successful cached loading as sufficient offline verification.

Test with a clean browser profile or equivalent uncached environment.

## 35. Documentation Branding

Update existing English and Japanese documentation.

Review:

- README.md.
- English documentation index.
- Japanese documentation index.
- MkDocs configuration.
- Documentation favicon.
- Documentation logo.
- Quick Start guide.
- Search guide.
- Administration guide.
- Existing screenshots.

Use the same canonical Lantern brand assets.

Do not create visually inconsistent documentation-specific branding.

Document the following contributor information:

- Brand color palette.
- Logo asset locations.
- Theme architecture.
- Design token conventions.
- Icon system.
- Asset generation procedure.
- Accessibility requirements.

A suggested document location is:

```text
docs/
    en/
        development/
            design-system.md
    ja/
        development/
            design-system.md
```

Adapt paths to the existing documentation structure.

Update navigation entries where necessary.

Do not introduce a new documentation framework.

## 36. Release Package Integration

Inspect the existing GitHub Actions release workflow and publishing scripts.

Ensure that all required assets are included in the actual published application.

Verify applicable files:

- SVG logos.
- Favicons.
- ICO files.
- CSS files.
- Theme initialization scripts.
- SVG icons.
- Third-party license notices.
- Existing localized resources.

Validate Windows and Linux release archives.

Verify that branding assets resolve after extracting the actual release package into a clean directory.

Do not rely exclusively on development server behavior.

Preserve existing release packaging conventions.

Do not weaken release validation.

# UX-3.8 — Accessibility and Regression Verification

## 37. Accessibility Requirements

Target WCAG AA contrast requirements.

Verify applicable text contrast ratios:

- Normal text: at least 4.5:1.
- Large text: at least 3:1.
- Applicable non-text interface elements: at least 3:1.

Evaluate both Light and Dark themes.

Ensure:

- Visible keyboard focus indicators.
- Accessible icon-only buttons.
- Accessible search controls.
- Accessible theme selection.
- Correct form labels.
- Understandable validation messages.
- Appropriate semantic headings.
- Understandable screen reader output.
- Keyboard navigation.
- Browser zoom support.
- Reduced-motion preferences where applicable.

Decorative icons must not create unnecessary screen reader output.

Do not rely exclusively on color to communicate:

- Selected search mode.
- Active navigation.
- Service status.
- Validation errors.
- Disabled controls.

Adjust the proposed color palette where necessary to meet accessibility requirements.

## 38. Responsive Layout

Verify the search and administration interfaces at representative viewport widths:

```text
360 px
768 px
1024 px
1440 px
1920 px
```

Verify browser zoom at representative settings, including 200%.

Requirements:

- Search controls remain usable.
- Search results remain readable.
- Long filenames do not cause horizontal overflow.
- Long filesystem paths wrap or truncate appropriately.
- Japanese text remains readable.
- Highlighted snippets remain visible.
- Navigation remains accessible.
- Administrative forms remain usable.
- Tables provide controlled overflow where necessary.

Do not require a separate mobile application.

Keep desktop technical-document search as the primary use case while maintaining reasonable responsive behavior.

## 39. Localization

Preserve existing English and Japanese localization.

Localize newly introduced:

- Theme selection labels.
- Navigation labels.
- Loading messages.
- Empty-result messages.
- Error messages.
- Accessible action labels.
- Tooltips.
- Status labels.

Keep Lantern as the product name across languages.

The tagline may remain in English as part of the brand identity.

Do not translate indexed document content.

Ensure that Japanese text does not overflow controls designed primarily for English.

## 40. Functional Regression Testing

Add or update tests using the existing test infrastructure.

Cover at least:

### Search Functionality

- Search home page.
- Keyword Search.
- Hybrid Search.
- Search mode switching.
- Search mode persistence.
- Category filtering.
- Pagination.
- Zero-result searches.
- Query-aware snippets.
- Highlighted titles.
- Representative semantic passages.
- Source location metadata.
- Document-level deduplication.

### Document Access

- Existing document links.
- Inline viewing where permitted.
- Download actions.
- Copy Path.
- Copy Dir.
- Copy URL.
- Disabled document access.
- Existing access restrictions.

### Administration

- Administrator login.
- Administrator logout.
- Protected administration routes.
- Existing crawler management.
- Existing configuration forms.
- Antiforgery-protected submissions.
- Service status presentation.
- Existing indexing actions.

### Themes

- Default System theme.
- Explicit Light theme.
- Explicit Dark theme.
- Theme persistence.
- Theme changes across navigation.
- Operating system preference changes.
- Browser storage failure fallback.
- Initial theme application.
- Prerendering compatibility.

### Static Assets

- Logo availability.
- Favicon availability.
- CSS availability.
- Theme script availability.
- Local icon availability.
- Correct asset resolution under supported PathBase configurations.

### Recovery

- Blazor reconnect behavior.
- Search service unavailable state.
- Embedding service unavailable state.
- Empty search results.
- Not Found presentation.
- Existing error reporting.

Do not weaken existing tests.

## 41. Visual Regression Verification

Capture before-and-after screenshots.

Include:

1. Search home page.
2. Search results page.
3. Empty search results.
4. Administration login page.
5. Administration overview.
6. Crawler management.
7. Indexing jobs.
8. Settings.
9. Service unavailable state.
10. Blazor reconnect interface, where practical.

Capture both Light and Dark theme variants.

Use representative English and Japanese content.

Include long document names and filesystem paths.

Prefer the existing browser automation infrastructure for reproducible screenshots.

Do not add a large browser testing framework if an equivalent tool is already available.

If automated visual comparison is introduced, avoid brittle pixel-perfect assertions against operating-system-specific font rendering.

## 42. Production Release Verification

Verify the actual published Lantern release package.

Test Windows and Linux using the existing release infrastructure.

Do not force:

```text
ASPNETCORE_ENVIRONMENT=Development
```

Verify:

1. Lantern starts successfully in Production.
2. Search home displays Lantern branding.
3. Search results display the branded header.
4. Browser favicon identifies Lantern.
5. Browser titles are correct.
6. Light theme works.
7. Dark theme works.
8. System theme works.
9. Theme preference persists.
10. Search modes remain available.
11. Query-aware highlighting remains functional.
12. Hybrid relevance settings remain unchanged.
13. Existing document access remains functional.
14. Existing clipboard actions remain functional.
15. Administrator login remains functional.
16. Antiforgery-protected forms remain functional.
17. Administration navigation remains functional.
18. Static branding assets are available.
19. Presentation works without external network access.
20. No default Blazor branding remains in ordinary user-facing screens.

Preserve existing release smoke test requirements.

Extend release smoke tests with bounded, deterministic branding and theme checks where practical.

Do not increase release test instability through unnecessary screenshot assertions.

## 43. Performance Requirements

The branding enhancement must not materially increase application startup time or search latency.

Avoid:

- Large JavaScript bundles.
- Large frontend framework dependencies.
- Unnecessary web fonts.
- Oversized raster assets.
- Repeated theme initialization.
- Repeated server requests for visual preferences.
- Additional Meilisearch requests.
- Additional embedding requests.
- Expensive rendering animations.

Measure representative:

- Initial page load time.
- Static asset transfer size.
- Search result rendering time.
- Theme initialization behavior.
- Published package size.

Compare against the previous application version where practical.

Keep the presentation layer lightweight.

## 44. Backward Compatibility

Existing Lantern installations must remain functional without configuration changes.

Preserve:

- Existing document databases.
- Existing search indexes.
- Existing embeddings.
- Existing crawler definitions.
- Existing administrator credentials.
- Existing search configuration.
- Existing document access policies.
- Existing deployment configuration.
- Existing URLs and routes.

Branding changes must not require:

- Recrawling.
- Reindexing.
- Embedding regeneration.
- Database replacement.
- Authentication migration.
- New external services.

Avoid introducing database migrations solely for theme preferences.

Store visual preferences locally in the browser.

## 45. Non-Goals

The following items are outside the scope of UX-3:

- Search engine redesign.
- Meilisearch replacement.
- Embedding model replacement.
- Hybrid relevance tuning.
- Ranking score threshold changes.
- Semantic ratio changes.
- Chunking redesign.
- Document Access API redesign.
- Authentication redesign.
- New administrative business features.
- New dashboard backend.
- Frontend framework replacement.
- React or Vue migration.
- Tailwind migration solely for branding.
- Desktop helper application.
- PWA implementation.
- External analytics.
- Cloud dependencies.
- Marketing website development.

Keep the implementation focused on product identity, usability, accessibility, and visual consistency.

## 46. Prohibited Workarounds

Do not:

- Copy an existing product's logo.
- Use unlicensed brand assets.
- Introduce external runtime font dependencies.
- Introduce external runtime icon dependencies.
- Require internet access for UI rendering.
- Replace functional search components with non-functional mockups.
- Remove existing search capabilities.
- Hide errors to improve appearance.
- Fabricate dashboard statistics.
- Fabricate search result metadata.
- Disable HTML encoding.
- Render untrusted search content as raw HTML.
- Disable authentication or authorization.
- Disable antiforgery protection.
- Force Development mode.
- Remove document access restrictions.
- Change relevance thresholds for visual purposes.
- Rebuild existing indexes.
- Regenerate embeddings.
- Disable existing regression tests.
- Skip mandatory release verification.

## 47. Acceptance Criteria

UX-3 is complete when:

### Brand Identity

- [ ] Lantern has an original and recognizable product logo.
- [ ] The logo remains recognizable at favicon sizes.
- [ ] Light and Dark logo variants are visually consistent.
- [ ] Browser favicon identifies Lantern.
- [ ] Browser titles identify Lantern.
- [ ] Windows executable branding is updated where supported.
- [ ] Remaining default Blazor branding is removed from ordinary user-facing interfaces.

### Design System

- [ ] Centralized design tokens are available.
- [ ] Shared typography is consistent.
- [ ] Shared spacing and component styling are consistent.
- [ ] A unified icon system is used.
- [ ] Status colors remain distinct from brand colors.
- [ ] Brand assets are maintained in canonical locations.

### Themes

- [ ] Light theme works correctly.
- [ ] Dark theme works correctly.
- [ ] System theme works correctly.
- [ ] Theme preferences persist.
- [ ] Theme changes work across all applicable pages.
- [ ] Theme handling works with Blazor prerendering.
- [ ] Initial theme rendering does not produce a noticeable incorrect-theme flash under normal conditions.

### Search Interface

- [ ] Search home uses the Lantern identity.
- [ ] Search results use a compact branded header.
- [ ] Keyword and Hybrid options remain available.
- [ ] Existing search relevance behavior remains unchanged.
- [ ] Query-aware snippets remain functional.
- [ ] Source location information remains correct.
- [ ] Document actions remain functional.
- [ ] Empty-result states remain usable.

### Administration

- [ ] Administration layout uses the Lantern design system.
- [ ] Administration navigation remains functional.
- [ ] Administration login is branded.
- [ ] Existing authentication remains functional.
- [ ] Existing antiforgery protection remains functional.
- [ ] Existing administration operations remain functional.
- [ ] Service status information remains accurate.

### Accessibility and Deployment

- [ ] Applicable WCAG AA contrast requirements are met.
- [ ] Keyboard navigation remains functional.
- [ ] Icon-only actions have accessible names.
- [ ] Japanese and English content remains readable.
- [ ] Responsive layouts remain usable.
- [ ] No external presentation resources are required.
- [ ] Existing installations remain compatible.
- [ ] Automated regression tests pass.
- [ ] Published Windows release verification succeeds.
- [ ] Published Linux release verification succeeds.
- [ ] English and Japanese documentation is updated.

Do not report UX-3 as complete if branding assets are only available in the development environment or if essential functionality has regressed.

## 48. Implementation Report

Provide a final implementation report containing:

### Executive Summary

- Branding changes.
- Main visual improvements.
- Preserved functionality.
- Remaining limitations.

### Brand Identity

- Logo design rationale.
- Created SVG assets.
- Created favicon assets.
- Created ICO assets.
- Canonical asset locations.
- Final color palette.
- Icon library selection.
- Applicable third-party licenses.

### Design System

- CSS design token architecture.
- Typography.
- Theme architecture.
- Theme persistence.
- Blazor prerendering considerations.
- Shared components.
- Removed obsolete template assets.

### User Interface

- Search home changes.
- Search result changes.
- Administration layout changes.
- Administration login changes.
- Loading state changes.
- Error state changes.
- Reconnect state changes.
- Accessibility improvements.
- Responsive layout improvements.

### Visual Verification

Provide before-and-after screenshots of the required application pages.

Include Light and Dark theme variants.

### Functional Verification

- Unit test results.
- Integration test results.
- Browser test results.
- Authentication verification.
- Antiforgery verification.
- Search regression verification.
- Document access verification.
- Clipboard verification.
- Offline verification.

### Release Verification

- Windows release results.
- Linux release results.
- Static asset verification.
- Windows executable icon verification.
- Production environment verification.
- Release package size comparison.

### Maintenance

- Modified files.
- Documentation changes.
- New development utilities, if any.
- Known limitations.
- Recommended follow-up improvements.

Clearly distinguish completed implementation, measured results, design decisions, assumptions, and untested scenarios.

Never claim successful verification for scenarios that have not actually been tested.
