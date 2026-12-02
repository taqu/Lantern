# Lantern — Product Branding and Visual Identity

## 1. Objective

Replace the remaining default Blazor visual identity with a cohesive, independent Lantern product identity.

Lantern has reached a stage where its core search functionality is becoming stable. The next step is to improve product presentation, usability, visual consistency, and professional appearance.

Introduce a unified branding system covering the search interface, administration interface, browser identity, application icons, themes, and documentation.

This task must not change the search engine architecture or existing application functionality.

## 2. Brand Identity

Use the following proposed product identity:

- Product name: Lantern
- Tagline: Illuminate your knowledge.
- Symbol: A lantern containing a light or flame.
- Primary brand color: Amber.
- Supporting colors: Deep Navy and Slate.
- Design characteristics: Minimal, reliable, professional, calm, and technical.

The visual identity should communicate discovering useful knowledge within a large collection of information.

Avoid making the application look like a generic Blazor demonstration project or a consumer-oriented marketing website.

Do not imitate Google's logo or visual identity. Google-style search simplicity is a usability reference only.

## 3. Investigate the Existing UI

Inspect:

- Razor layouts and components.
- Search home page.
- Search results page.
- Administration pages.
- Administration login page.
- Navigation components.
- Existing CSS files.
- Bootstrap dependencies.
- Existing icon dependencies.
- Favicon and application icons.
- Blazor loading and error UI.
- Existing theme implementation.
- Static asset packaging.
- English and Japanese documentation.

Identify all remaining default Blazor template branding.

Record the existing visual appearance before implementation.

Preserve existing working behavior.

## 4. Create Brand Assets

Create original, scalable Lantern brand assets.

Provide:

- Lantern symbol SVG.
- Horizontal Lantern logo for light backgrounds.
- Horizontal Lantern logo for dark backgrounds.
- SVG favicon.
- Multi-resolution ICO favicon.
- Windows application ICO icon.

The symbol should depict a simplified lantern with a light or flame.

Design requirements:

- Recognizable at small sizes.
- Clear silhouette.
- Minimal geometric complexity.
- Suitable for light and dark backgrounds.
- Consistent proportions.
- No dependency on external image services.
- No embedded raster assets in the primary SVG logos.
- No unlicensed third-party graphics.

Ensure the ICO files include appropriate small and large icon resolutions.

Use the existing repository conventions for storing brand assets.

A suggested location is:

```text
src/Lantern.Web/wwwroot/branding/
```

## 5. Color System

Introduce a centralized CSS design token system.

Use the following proposed brand colors:

| Token | Value |
|---|---|
| Lantern Amber | #E9B65C |
| Deep Amber | #B37C25 |
| Deep Navy | #151D27 |
| Slate | #253140 |
| Paper | #F7F8FA |
| Mist | #AAB6C5 |

Use the following initial theme values:

| Token | Light | Dark |
|---|---|---|
| Background | #F7F8FA | #151D27 |
| Surface | #FFFFFF | #202B38 |
| Text | #253140 | #F2F4F7 |
| Secondary text | #596575 | #AAB6C5 |
| Accent | #966316 | #E9B65C |
| Link | #245DA8 | #91BCF5 |
| Border | #DDE2E8 | #354252 |
| Hover | #EEF1F5 | #293646 |

These values are initial design targets. Adjust individual shades if accessibility testing identifies insufficient contrast.

Keep brand colors separate from semantic status colors.

Success, warning, error, and informational states must remain visually distinguishable.

Do not use amber excessively.

## 6. Design Tokens and CSS Architecture

Centralize reusable styling values using CSS custom properties.

Include tokens for:

- Brand colors.
- Background colors.
- Surface colors.
- Text colors.
- Link colors.
- Border colors.
- Status colors.
- Typography.
- Font sizes.
- Spacing.
- Border radii.
- Shadows.
- Focus indicators.

Reuse the existing CSS organization where practical.

Avoid duplicating color values across unrelated Razor components.

Do not introduce a large CSS framework solely for branding.

Preserve Bootstrap where existing components depend on it, unless its removal can be performed safely without unrelated changes.

Override or remove unwanted default Blazor styles.

## 7. Theme Support

Provide three theme preferences:

- System.
- Light.
- Dark.

Use the operating system color preference when System is selected.

Persist the selected preference locally in the browser.

Theme switching must:

- Work without administrator authentication.
- Work across search and administration pages.
- Survive page refreshes.
- Survive application navigation.
- Avoid unnecessary server requests.
- Avoid an incorrect-theme flash during initial page loading.
- React to system theme changes when System mode is selected.

Apply the initial theme before the main application interface is rendered where practical.

Use a shared theme implementation rather than separate theme logic for each layout.

Ensure native browser controls respect the active color scheme.

## 8. Typography

Use readable, professional typography suitable for technical documents.

Prefer system fonts with appropriate Japanese fallbacks.

Do not require Google Fonts or other external font services.

Support:

- English.
- Japanese.
- Mixed-language content.
- Technical identifiers.
- Long filenames.
- Filesystem paths.
- Source code fragments.

Use consistent typography across headings, search result titles, snippets, metadata, buttons, and navigation.

Use a monospace font stack for logs and technical values where appropriate.

## 9. Unified Icon System

Replace inconsistent or default template icons with a unified SVG icon system.

Prefer an existing compatible icon library or locally bundled Lucide SVG icons.

Include icons for:

- Search.
- Hybrid Search.
- Administration.
- Overview.
- Crawlers.
- Indexing jobs.
- Search engine.
- Embedding service.
- Documents.
- Web pages.
- Copy path.
- Copy directory.
- Open external link.
- Settings.
- Logs.
- Service status.
- Refresh.
- Reindex.
- Light theme.
- Dark theme.
- System theme.

Use consistent stroke widths, dimensions, alignment, and visual weight.

Avoid emoji-based interface icons.

Include required third-party license notices when applicable.

Create a reusable icon component if the existing component architecture benefits from it.

Do not load icons from external CDNs.

## 10. Search Home Page

Redesign the search home page using the Lantern brand identity.

The primary content should consist of:

- Lantern symbol and wordmark.
- Product tagline.
- Prominent search input.
- Keyword and Hybrid search mode selector.
- Existing category controls where applicable.

Keep secondary navigation unobtrusive.

Avoid unnecessary cards, decorative panels, dashboard statistics, and marketing content.

The search field must remain the primary focus of the page.

Preserve all existing search submission behavior.

Preserve keyboard navigation and autofocus behavior where supported.

## 11. Search Results Page

Introduce a compact branded search header.

Preserve the existing search results functionality.

Maintain:

- Search query.
- Keyword and Hybrid mode selector.
- Selected search mode.
- Category filters.
- Pagination.
- Result counts.
- Query-aware snippets.
- Keyword highlighting.
- Representative semantic passages.
- Document-level deduplication.
- Clipboard actions.
- Existing navigation behavior.

Use a clear visual hierarchy:

1. Source information.
2. Document title.
3. Relevant highlighted snippet.
4. Secondary metadata.
5. Compact result actions.

Prefer whitespace over excessive borders.

Use bold text for keyword highlighting.

Do not use large colored highlight backgrounds.

Avoid displaying numerical ranking scores in the normal search interface.

Do not modify ranking thresholds, semantic ratios, or search algorithms as part of this task.

## 12. Administration Layout

Replace the default Blazor sidebar and navigation appearance.

Use a professional administration layout with:

- Lantern wordmark or symbol.
- Deep Navy navigation sidebar.
- Consistent navigation icons.
- Clear active navigation state.
- Restrained amber accents.
- Responsive content area.
- Consistent page titles.
- Shared form styling.
- Shared status indicators.
- Shared table styling.

Preserve all existing administration routes and functionality.

Do not remove existing administrative features.

Do not introduce fabricated statistics or service status values.

Use actual application data for existing overview and status components.

Do not add a new dashboard backend solely for branding.

## 13. Administration Login Page

Replace the default login page appearance with a branded Lantern login experience.

Include:

- Lantern logo.
- Clear administration heading.
- Existing authentication fields.
- Existing validation messages.
- Existing authentication errors.
- Accessible form controls.
- Theme support.

Preserve authentication, authorization, antiforgery protection, and session behavior.

Do not introduce authentication architecture changes.

Do not require Development mode.

Verify operation in the published Production release package.

## 14. Browser and Application Identity

Replace default template identity assets.

Update:

- Browser favicon.
- Browser page titles.
- Application metadata.
- Windows executable icon where supported.
- Existing desktop or shortcut icons where applicable.

Use appropriate page titles, such as:

```text
Lantern
Light Probe — Lantern
Administration — Lantern
Settings — Lantern
```

Construct page titles safely from the current application state.

Remove obsolete Blazor favicon assets if they are no longer referenced.

Do not add executable icon settings to unrelated projects.

## 15. Loading and Error States

Replace remaining generic template presentation where appropriate.

Review:

- Application loading indicators.
- Search loading indicators.
- Empty search results.
- Connection interruption states.
- Blazor reconnect interface.
- Unhandled error interface.
- Not Found pages.
- Access Denied pages.
- Search service unavailable messages.

Use the Lantern visual language consistently.

Preserve all functional error reporting, retry actions, recovery behavior, and security restrictions.

Do not hide or suppress errors merely to improve visual appearance.

Do not expose sensitive exception details in Production.

## 16. Shared Components

Reuse shared presentation components where practical.

Potential components include:

- LanternLogo.
- LanternIcon.
- ThemeToggle.
- SearchHeader.
- StatusIndicator.
- EmptyState.

These names are illustrative.

Follow the existing component organization and naming conventions.

Avoid excessive abstraction.

Do not duplicate existing equivalent components.

Keep branding components independent of search and administration business logic.

## 17. Offline and On-Premises Operation

Lantern must remain fully functional without internet connectivity.

All branding resources must be served locally.

Do not introduce runtime dependencies on:

- External icon CDNs.
- External font services.
- Remote CSS frameworks.
- Remote JavaScript frameworks.
- Remote logo assets.
- Analytics services.
- Tracking services.

Use locally bundled assets and preserve required license notices.

Verify the complete application while external network access is unavailable.

## 18. Accessibility and Responsive Design

Verify:

- Appropriate foreground and background contrast.
- Visible keyboard focus indicators.
- Accessible icon-only buttons.
- Screen reader labels.
- Accessible theme controls.
- Keyboard navigation.
- Light and dark theme readability.
- Browser zoom support.
- Responsive search layouts.
- Responsive administration layouts.
- Long filename and path handling.
- Japanese text rendering.

Target WCAG AA contrast requirements for normal text and applicable interface components.

Do not rely exclusively on color to communicate service status or selection state.

Decorative icons should not create unnecessary screen reader output.

## 19. Documentation Branding

Update existing project documentation to use the Lantern identity.

Where applicable, update:

- README.md.
- English documentation.
- Japanese documentation.
- MkDocs configuration.
- Documentation logo.
- Documentation favicon.
- Installation guide screenshots.
- Search guide screenshots.
- Administration guide screenshots.

Use existing documentation infrastructure.

Do not introduce a new documentation framework as part of this task.

Document the brand colors, asset locations, and theme architecture for future contributors.

## 20. Release Packaging

Verify that the published release packages include all required branding assets.

Check:

- Windows x64 release package.
- Linux x64 release package.
- Static web assets.
- CSS files.
- JavaScript files.
- SVG icons.
- Favicon files.
- Windows executable icon.
- Applicable third-party license notices.

Verify that assets resolve correctly from the published application.

Do not rely exclusively on assets available in the source tree or development environment.

Preserve the existing GitHub Actions release workflow and smoke tests.

Do not force ASPNETCORE_ENVIRONMENT=Development.

## 21. Regression Testing

Add or update tests where practical using the existing infrastructure.

Verify:

| Scenario | Expected behavior |
|---|---|
| Search home | Lantern branding displayed |
| Search results | Branded header displayed |
| Keyword Search | Existing behavior preserved |
| Hybrid Search | Existing behavior preserved |
| Search mode switching | Selector remains available |
| Search snippets | Highlighting preserved |
| Search pagination | Existing behavior preserved |
| Clipboard actions | Existing behavior preserved |
| Administration login | Authentication preserved |
| Administration navigation | All existing routes accessible |
| Light theme | Correct theme tokens applied |
| Dark theme | Correct theme tokens applied |
| System theme | OS preference respected |
| Refresh | Theme preference preserved |
| Offline operation | All branding assets available |
| Long document paths | No horizontal overflow |
| Japanese documents | Correct text rendering |
| Production release | No missing static assets |
| Blazor reconnect | Existing recovery behavior preserved |

Avoid weakening existing tests to accommodate visual changes.

## 22. Visual Verification

Provide before-and-after screenshots of:

- Search home page.
- Search results page.
- Administration login page.
- Administration overview.
- Crawler management page.
- Settings page.
- Empty search results.
- Error or unavailable service state.

Capture both light and dark theme variants.

Use representative English and Japanese content.

Inspect the actual published application in addition to the development build.

## 23. Non-Goals

The following items are outside the scope of this task:

- Search engine redesign.
- Embedding model replacement.
- Relevance tuning.
- Index rebuilding.
- Authentication redesign.
- New administration features.
- New dashboard statistics.
- Complete frontend framework replacement.
- React or Vue migration.
- Tailwind migration solely for branding.
- External analytics.
- Cloud dependencies.
- Marketing website development.

Keep the implementation focused on product identity and visual consistency.

## 24. Acceptance Criteria

The implementation is complete when:

1. Lantern has an original and recognizable logo.
2. Default Blazor branding is removed from user-facing interfaces.
3. Browser favicon and titles identify Lantern.
4. The Windows application icon identifies Lantern where applicable.
5. Search and administration interfaces share a coherent design system.
6. Light, Dark, and System themes work correctly.
7. Theme preferences persist.
8. A consistent icon system is used.
9. English and Japanese content remains readable.
10. All existing search functionality is preserved.
11. All existing administration functionality is preserved.
12. Authentication and antiforgery protections remain functional.
13. No external network resources are required for presentation.
14. Published release packages contain all required branding assets.
15. Production verification succeeds.
16. Documentation reflects the new product identity.
17. Regression tests pass.

## 25. Implementation Report

Provide a final implementation report containing:

- Identified default Blazor branding.
- Created brand assets.
- Logo design rationale.
- Design token architecture.
- Theme implementation.
- Icon library selection.
- Modified components.
- Modified files.
- Removed obsolete assets.
- Accessibility verification.
- Before-and-after screenshots.
- Offline verification results.
- Windows and Linux release verification results.
- Regression test results.
- Remaining limitations.

Clearly distinguish completed implementation work from proposed future improvements.
