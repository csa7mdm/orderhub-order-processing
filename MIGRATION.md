# MIGRATION.md — OrderHub Order Processing to .NET 8

## Approach: Strangler Fig behind a routing facade

A big-bang rewrite is off the table: the system cannot go offline, the legacy
class is the only spec, and Razor pages plus ASMX services depend on
`OrderProcessor` directly. So we strangle it, one responsibility at a time.

**Phase 0 — Pin behaviour (weeks 1–2).** Write characterisation tests against
the legacy class using recorded production inputs, focusing on pricing
(tier discounts, embroidery surcharges) and failure strings callers parse
today. These tests become the contract for the new code.

**Phase 1 — Extract a seam (weeks 2–4).** Introduce an `IOrderProcessor`
interface inside the legacy app and route all WebForms/ASMX callers through
it. No behaviour change — this is the strangler's anchor point.

**Phase 2 — New service, side by side (weeks 4–12).** Stand up the .NET 8
service in this repo as a separate deployable. The legacy `IOrderProcessor`
implementation gains a feature-flagged HTTP adapter that forwards to the new
service. We run **shadow traffic** first: every real order is also sent to
the new service in dry-run mode (no payment, no email) and results are
diffed. Pricing mismatches are bugs in our understanding of the spec, found
before any parent is affected.

**Phase 3 — Incremental cutover (weeks 12–20).** Flip the flag school-by-
school, starting with low-volume schools, well before the August peak. Both
paths write to the same database, so rollback is a flag flip, not a data
migration.

**Phase 4 — Retire (weeks 20–24).** Delete the legacy class, remove the
adapter, point Razor/ASMX callers at the new API directly or migrate them in
the same fashion.

This fits the context because it never requires downtime, gives leadership a
rollback lever at every step, and front-loads the riskiest unknown — the
undocumented rules inside 1,800 lines — into cheap test work instead of a
production incident.

## Risk I'd surface to leadership first

**The legacy class is the only specification.** Eighteen hundred lines of
school-specific branches almost certainly contain rules nobody remembers
agreeing to. Some of those "rules" are bugs schools now depend on. Migration
will surface them, and each one needs a business decision — preserve or fix —
not an engineering one. I'd ask for a named product owner with authority to
make those calls quickly, otherwise the six-month timeline belongs to the
slowest email thread, not the engineering team.
