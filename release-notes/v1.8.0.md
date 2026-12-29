# v1.8.0 — Streamed uploads, and a steadier devices screen

## New

- Each device card now carries its connectivity in the status dot alone — filled for online, hollow for
  offline — so an outdated agent or a failed update rides as its own badge instead of replacing the status,
  and a reachable-but-outdated device never loses its online signal. Onboarding moved to its own screen: a
  one-line "Finish setting up" banner on the devices page opens the checklist and brings you back, so the
  checklist and the grid never share the screen ([#446](https://github.com/fkauanGIT/StealthDesk/pull/446)).

## Fixes

- Uploading a large file no longer reads the whole file into the browser's memory before sending it. On a
  modern browser over a secure connection the upload now streams straight to the server, so a file near the
  size limit won't exhaust the tab; anywhere else it uploads as before
  ([#306](https://github.com/fkauanGIT/StealthDesk/issues/306)).
