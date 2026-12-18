# Behavioral observe-only anti-bot (#1194)

## Mode

`FINEAGE_BEHAVIORAL_OBSERVE_ENABLED=1` starts bounded ingestion on Zone boot. The pipeline **never** kicks, bans,
restricts commands, or mutates gameplay state. Elevated scores emit structured `behavioral_risk_observed` security
events only.

## Event schema

- Version: `BehavioralEventSchema.CurrentVersion` (see `Fineage.Security.Behavior`).
- Kinds: session enter/leave, move start, attack intent.
- Published from the simulation thread via non-blocking `TryPublish`; full queue increments `DroppedFull`.

## Features and scoring

- Sliding window (5 minutes): action interval mean/variance/CV, path-cell repetition, farming context labels.
- Rule-based scorer version `BehavioralRiskScorer.ScoreVersion` with per-rule evidence strings.
- Long-session legitimate grinding is contextualized (`long_session_grind` suppresses macro interval rule alone).

## Retention, privacy, operator access

- Observe-only logs follow the same retention as other `Fineage.Security` events (operator log pipeline).
- Events carry character object id and optional account label already used in Zone; no new PII fields.
- Operator access: same RBAC/audit track as #991 (admin review); no player-facing exposure.
- Investigation-grade persistence is **not** in this slice; durable storage lands with the SecurityEvent pipeline epic.

## Performance

- No database or network I/O on the simulation thread.
- Background worker thread; default queue 16k events with explicit drop metrics.