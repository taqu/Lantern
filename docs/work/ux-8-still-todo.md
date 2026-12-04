Still to do
- Mention the Helper in docs/security.md, docs/administration.md and docs/release.md.
- Write the final implementation report (spec §84). It should use the measurements above:
  - Helper startup about 85 ms; dialog shown about 0.5 s after the click.
  - Ticket issue about 1 ms on the server, 3–4 ms end to end.
  - Peak memory 39–72 MB.
  - Helper size 15.2 MB on Windows, 17.8 MB on Linux; the Linux package is 11.0 MB.
- Remove the Helper's LANTERN_DESKTOP_HELPER_CONFIG_DIR setting if you don't want it. It lets a custom config folder be used and is documented in the code only.
