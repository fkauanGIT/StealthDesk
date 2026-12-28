# v1.7.0 — A clearer devices screen, and steadier downloads

## New

- The devices screen was rebuilt around a card grid: each device shows its status, CPU, memory and storage
  at a glance, who's signed in, and one-click actions, with a grid/list toggle, a search box, and status
  filter chips that carry their own counts. A tenant with no devices yet now sees a short set-up checklist
  that tracks real progress — add a device, bring in the team, decide who can do what — each step ticking
  off as it's done ([#442](https://github.com/fkauanGIT/StealthDesk/issues/442)).

## Fixes

- Downloading a file another program holds open no longer fails, and a folder's zip is no longer failed just
  because one file inside it couldn't be read ([#304](https://github.com/fkauanGIT/StealthDesk/issues/304)).
- Downloading a folder as a zip no longer fails as "not found" after 30 seconds while the device is still
  building it; the zip now streams straight into the download instead of waiting on a temporary file
  ([#305](https://github.com/fkauanGIT/StealthDesk/issues/305)).
