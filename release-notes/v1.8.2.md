# v1.8.2 — Faster wake

## Fixed

- Waking an offline device no longer slows to a crawl when a neighbor on the same network has
  gone to sleep. Every one of the target's MAC addresses is sent in a single request per
  neighbor, and the neighbors are asked at once, so an unresponsive one costs about one timeout
  for the whole request instead of one per neighbor per address.

## Maintenance

- Updated NuGet dependencies.
