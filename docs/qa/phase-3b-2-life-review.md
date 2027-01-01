# Phase 3b-2 — periodic life review (offline)

Refs #1565. Builds on Phase 3a `IAiSupervisor` anomaly callbacks.

## Mechanism

- Per-bot `QaLifeReviewTracker` opens a window (`FINEAGE_QA_LIFE_REVIEW_INTERVAL_SECONDS`, default 1800). Invalid values **fail fast** at runner start.
- After each scenario step, `QaLifeReviewBridge` records digest fields (XP/adena/deaths/relogs/zones/stuck/consumables). Counters survive relogs and net death XP loss.
- At window end (or once at run end for short runs), `QaLifeReviewHost` runs **`OfflineLifeReviewEvaluator` only** — never HTTP, even when anomaly supervisors add HTTP later.
- Artifacts:
  - `supervisor-reviews/` — every review JSON.
  - `supervisor-repro/` — anomaly repros (Phase 3a).
  - `supervisor-review-repro/` — repro companion **only** for suspicious life reviews.

Verdict `no_issue_found` means the offline heuristic saw no pattern; it does **not** claim human-like play. Shopping/party/test steps with zero XP are expected. `"outside"` zones are recorded, not errors, unless the hunting catalog reference itself is broken.

## Report

`qa-report.json` includes optional `lifeReview` counts (`reviewsWritten`, `suspiciousReviews`, `unfinishedEvaluations`).