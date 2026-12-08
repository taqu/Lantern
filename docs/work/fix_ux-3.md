# UX-3 Verification and Corrective Implementation
## UI Consistency, Theme Stability, and Typography

### 1. Background

Manual verification of the previously implemented UX-3 has revealed several visual defects in the Lantern administration interface.

The current implementation does not provide a stable and consistent user interface.

Observed issues include:

- Theme selector icons change alignment when switching themes.
- Sidebar navigation links appear partially unstyled.
- Navigation icons are positioned too close to the sidebar edge.
- Typography lacks a consistent visual hierarchy.
- Navigation items and footer actions have inconsistent spacing and alignment.
- Active navigation and theme selection states are not sufficiently distinguishable.
- The overall interface appears visually unfinished.

Audit and correct the existing UX-3 implementation rather than introducing an unrelated UI redesign.

### 2. Objectives

- Eliminate layout shifts caused by theme switching.
- Establish a consistent visual design system.
- Correct typography, spacing, alignment, and icon usage.
- Ensure consistent styling across public and administration pages.
- Provide reliable Light, Dark, and System themes.
- Prevent visual regressions through automated browser tests.

### 3. Audit the Existing UX-3 Implementation

Review the original UX-3 requirements and the current implementation.

Inspect:

- Shared layout templates
- Razor pages and partial views
- Shared UI components
- Global stylesheets
- Page-specific stylesheets
- CSS variables and theme definitions
- Theme initialization scripts
- Theme switching logic
- Navigation components
- SVG and icon styling
- Bootstrap or other existing CSS dependencies
- Static asset loading
- CSS specificity and stylesheet loading order

Identify whether the reported defects originate from:

- Missing stylesheet rules
- CSS specificity conflicts
- Incorrect stylesheet loading order
- Browser default styles
- Inconsistent component dimensions
- Conditional class changes
- Theme-dependent font metrics
- Incorrect SVG sizing
- Asset loading failures
- Incomplete migration to the shared design system

Do not assume that UX-3 is complete merely because theme switching functionality exists.

### 4. Establish a Shared Design System

Define a single authoritative set of design tokens using CSS custom properties.

The shared design system must cover:

- Background colors
- Surface colors
- Primary and secondary text colors
- Muted text colors
- Accent colors
- Border colors
- Hover states
- Active states
- Focus indicators
- Success, warning, and error colors
- Font families
- Font sizes
- Font weights
- Line heights
- Spacing
- Border radii
- Icon sizes
- Component dimensions

Preserve Lantern's existing visual identity, including its restrained gold accent color.

Avoid introducing unnecessary decorative elements, gradients, excessive shadows, or animations.

Theme-specific definitions should primarily override color tokens. Layout and typography tokens must remain consistent across themes.

### 5. Correct Theme Selector Layout

Implement a shared theme selector supporting:

- Light
- System
- Dark

Use a segmented control or an equivalent fixed-layout component.

All three buttons must have identical dimensions.

Requirements:

- Fixed button width and height.
- Consistent icon dimensions.
- Consistent internal padding.
- Horizontal and vertical centering.
- Consistent gaps between buttons.
- Stable border widths.
- Stable positioning of the selected indicator.
- Accessible names and keyboard interaction.
- Clearly distinguishable selected, hover, and focus states.

Do not change the following properties based on the selected theme:

- Width
- Height
- Padding
- Margin
- Border width
- Font size
- Line height
- Icon dimensions
- Alignment
- Flex or grid positioning

Use background colors, foreground colors, border colors, or non-layout-affecting outlines to indicate selection.

A recommended starting point is a 36 × 36 CSS pixel icon button with an 18 × 18 CSS pixel icon. Adapt these values to the existing design system if necessary, but keep them identical across all theme states.

Inspect the SVG viewBox and intrinsic icon dimensions to ensure visually consistent alignment.

Theme selection must not reconstruct the surrounding layout or replace elements unnecessarily.

### 6. Correct Theme Management

Maintain one authoritative theme state.

Distinguish between:

- User-selected theme preference
- Effective theme applied to the document

System mode must follow the operating system's color scheme.

Verify that:

- Theme preferences persist across navigation and reloads.
- Public and administration pages use consistent theme preferences.
- System preference changes are respected while System mode is selected.
- Explicit Light or Dark preferences are not overridden by system changes.
- Theme initialization occurs before the first visible page render where practical.
- Theme switching does not cause a flash of incorrect colors.
- Theme switching does not change component geometry.
- Theme switching does not unexpectedly move keyboard focus.

Reuse the existing persistence mechanism unless it is demonstrably defective.

### 7. Correct Administration Sidebar

Implement a consistent navigation component.

All navigation items must use:

- Identical row heights
- Consistent horizontal padding
- A fixed-width icon area
- Consistent icon dimensions
- Consistent icon-to-text spacing
- Vertically centered content
- Consistent font sizes and weights
- Clearly distinguishable hover and active states

Remove unintended browser-default link styling.

Navigation links must not appear as unstyled blue underlined hyperlinks.

Use an appropriate active navigation indicator without changing row dimensions.

Preserve accessible link semantics and keyboard focus indicators.

Verify all current administration navigation entries:

- Overview
- Crawlers
- Categories
- Jobs
- Search Index
- Settings
- MCP Integration
- System Status

Ensure that longer labels, including localized labels, do not overlap icons or escape the sidebar.

### 8. Correct Sidebar Footer

Apply the same component alignment rules to:

- Theme selector
- Public search
- Sign out

Requirements:

- Consistent horizontal padding.
- Consistent icon and label alignment.
- Consistent row heights.
- Stable footer positioning.
- Appropriate separation from navigation content.

The footer must not overlap navigation entries when the viewport height is reduced.

Provide appropriate sidebar scrolling behavior for smaller displays.

### 9. Establish Consistent Typography

Define and apply a shared typography hierarchy.

A recommended baseline is:

| Element | Font size | Font weight |
|---|---:|---:|
| Page title | 28–32px | 600 |
| Section heading | 18–20px | 600 |
| Card heading | 16–18px | 600 |
| Body text | 14–16px | 400 |
| Navigation label | 14px | 400–500 |
| Form label | 14px | 500 |
| Button label | 14px | 500 |
| Secondary information | 12–13px | 400 |

These values are design recommendations, not mandatory values if an equivalent consistent scale already exists.

Define explicit line heights.

Use a consistent system font stack with appropriate Japanese fallback fonts.

Verify English, Japanese, and mixed-language text rendering.

Avoid:

- Arbitrary font sizes in individual pages
- Inconsistent heading weights
- Excessive use of bold text
- Unintended browser-default link styling
- Theme-dependent typography
- Text clipping caused by rigid container heights

Do not introduce external font dependencies merely to correct typography.

Lantern must remain usable in offline and intranet environments.

### 10. Correct Overview Page

Review the administration Overview page as the initial visual reference.

Establish a clear visual hierarchy for:

- Search Engine
- Embedding & Hybrid Search
- Application

Use consistent section spacing and label-value alignment.

Ensure that long values, such as index names, remain readable at narrower viewport widths.

Apply shared styles to:

- Status information
- Section headings
- Labels and values
- Buttons
- Numeric values
- Secondary information

Use semantic status colors where appropriate, without relying exclusively on color to communicate status.

Preserve all existing operational information and functionality.

Do not remove useful diagnostic information merely to simplify the layout.

### 11. Apply the Design System Across All Pages

Do not limit corrections to the Overview page.

Audit every existing administration page and public search page.

Verify consistency of:

- Page headings
- Navigation
- Buttons
- Form controls
- Tables
- Cards
- Dialogs
- Dropdown menus
- Search result cards
- Pagination
- Status indicators
- Empty states
- Error messages
- Loading indicators
- Theme selectors

Extract reusable component styles where duplication exists.

Avoid page-specific overrides unless genuinely required.

Do not accumulate additional CSS overrides to hide underlying design-system defects.

### 12. Responsive Layout Verification

Verify the interface at representative viewport sizes:

- 1920 × 1080
- 1440 × 900
- 1280 × 720
- 1024 × 768
- 768 × 1024
- 390 × 844

Verify browser zoom at:

- 100%
- 125%
- 150%
- 200%

Check:

- Sidebar positioning
- Navigation visibility
- Footer positioning
- Theme selector alignment
- Text wrapping
- Form usability
- Table overflow
- Dialog positioning
- Horizontal scrolling
- Keyboard accessibility

The interface must not clip essential content or introduce unintended horizontal scrolling.

Where narrow-screen layouts require different navigation behavior, implement a consistent responsive solution.

### 13. Automated Theme Stability Tests

Add browser-based regression tests using the existing browser testing framework.

Use Playwright if no suitable browser testing framework exists.

Measure component bounding rectangles using getBoundingClientRect().

Capture measurements before and after theme changes for:

- Sidebar
- Navigation items
- Navigation icons
- Theme selector container
- Individual theme buttons
- Theme icons
- Sidebar footer
- Main content container
- Page title

For the same page and viewport, verify that changes in x, y, width, and height do not exceed a tolerance of one CSS pixel after theme transitions settle.

Test the following sequence:

Light → System → Dark → Light

Repeat the sequence at least ten times.

Verify that repeated theme switching does not cause cumulative layout drift.

Test System mode under both emulated light and dark operating-system preferences.

Also verify:

- Theme persistence after reload
- Theme persistence across navigation
- Keyboard navigation
- Selected-state accessibility
- Absence of unexpected horizontal overflow
- Absence of relevant browser console errors
- Successful loading of required static assets

Disable animations or wait for deterministic rendering conditions where necessary.

### 14. Visual Regression Testing

Create screenshot-based regression tests.

Capture representative pages in both Light and Dark themes.

At minimum, include:

- Public search
- Search results
- Administration Overview
- Crawlers
- Settings
- System Status

Use deterministic test data and a controlled browser environment.

Mask dynamic content where necessary, including uptime, timestamps, and changing operational values.

Include the sidebar and theme selector in the visual regression coverage.

Store and review approved baseline screenshots.

Do not automatically regenerate baselines to make failing tests pass.

Document the baseline update procedure.

Integrate the browser tests into the existing GitHub Actions workflow.

### 15. Accessibility Requirements

Verify:

- Keyboard navigation
- Visible focus indicators
- Accessible icon-only buttons
- Accessible names for theme controls
- Programmatically identifiable selected states
- Appropriate color contrast
- Semantic heading hierarchy
- Legible text in both themes
- Support for reduced-motion preferences

Target WCAG 2.2 AA for the affected components.

Use automated accessibility checks where practical and supplement them with manual verification.

### 16. Scope Restrictions

- Do not replace the existing frontend architecture.
- Do not migrate to React, Vue, or another frontend framework.
- Do not introduce an unnecessary UI framework.
- Do not redesign application functionality.
- Do not modify search or indexing behavior.
- Do not remove existing administration features.
- Do not introduce external CDN dependencies.
- Do not fix layout instability using arbitrary absolute positioning.
- Do not report completion based solely on successful compilation.

### 17. Required Deliverables

Provide:

1. An audit of the original UX-3 implementation.
2. Root cause analysis of the theme selector layout instability.
3. Updated shared design tokens and component styles.
4. Corrected theme selector.
5. Corrected administration sidebar and footer.
6. Consistent typography across application pages.
7. Automated theme stability tests.
8. Visual regression tests.
9. Updated CI workflow where required.
10. Before-and-after screenshots.
11. A verification report.

### 18. Acceptance Criteria

UX-3 must not be considered complete until:

- Theme switching no longer changes icon alignment.
- Theme switching does not change component geometry beyond the specified tolerance.
- Repeated theme switching does not produce cumulative layout drift.
- Navigation links no longer appear partially unstyled.
- Navigation icons and labels are consistently aligned.
- Sidebar navigation and footer styling are visually coherent.
- Typography follows a shared design system.
- Light, Dark, and System themes operate correctly.
- Theme preferences persist correctly.
- English and Japanese text render consistently.
- All existing pages have been audited.
- Responsive layout verification passes.
- Automated browser regression tests pass.
- Visual regression baselines have been reviewed.

### 19. Verification Report

The final report must include:

- Original UX-3 requirement compliance matrix
- Identified root causes
- Modified files
- Design token definitions
- Before-and-after screenshots
- Measured component geometry before and after theme switching
- Results of repeated theme switching tests
- Responsive layout test results
- Accessibility test results
- Visual regression test results
- Remaining limitations

Completion requires measurable evidence of layout stability and visual consistency, not merely the presence of theme-related CSS and JavaScript.
