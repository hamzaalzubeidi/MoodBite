# MoodBite full project readiness audit

Audit date: 2026-09-02  
Branch: `codex/audit`  
HEAD at audit start: `1a0b55c1a6feed30566159c66dc7154855aa5369`  
Scope: local source, tests, migrations, static assets, and project documentation. Secrets and secret-bearing configuration contents were not read.

## Executive summary

The solution builds and its existing automated suite passes, and the MVC/EF Core/Identity, bilingual RTL/LTR, theme, AI fallback, and clinic feature foundations are substantial. It is suitable for a controlled local market demonstration after correcting the clinic-linking workflow and avoiding real patient data.

It is not ready for paid production. The highest-risk issue is a confirmed authorization/privacy failure: any clinic member can link an arbitrary registered account by email while granting consent, after which the clinic can view extensive health data. Uploads are written beneath the public web root with weak validation, identity has no email verification or lockout, and startup uses `EnsureCreated` while swallowing migration/seeding failures. External AI receives health/profile data without an implemented consent, retention, or residency control. These require remediation and a staging verification gate before onboarding clinics.

## Verified current baseline

- Branch/worktree: `codex/audit`, `C:/Users/USER/Desktop/MoodBite-audit`; worktree was clean before the audit.
- `dotnet build MoodBite.slnx`: passed, 0 warnings, 0 errors.
- `dotnet test MoodBite.slnx --no-restore`: passed 124, failed 0, skipped 0.
- `git diff --check`: clean before report creation.
- Solution is ASP.NET Core MVC on .NET 10 with EF Core SQL Server and Identity. Controllers and areas generally use authorization attributes and POST anti-forgery validation.
- EF model has useful clinic indexes/check constraints and cascade/restrict relationships. User-owned rows are generally filtered by the current user in ordinary dashboard flows.
- Gemini, OpenFoodFacts, email fallbacks, custom error handling, health endpoints, and an audit-log service exist; resilience and operational controls are incomplete.
- Existing docs accurately describe the demo/production distinction in several places, but claims that startup seeding creates the current schema conflict with the migration-only production workflow (see C-02).

## Findings

### Critical

#### C-01 — Clinic member can self-link an arbitrary patient and grant consent

Status: **Confirmed**  
Owner: backend

Evidence: `Areas/Clinic/Controllers/PatientsController.cs:328-397` permits any member accepted by `CanAccessClinicAsync` (`:343-346`; membership helper `:736-745`) to find a user by email (`:348-356`) and create/reactivate a `ClinicPatient` with `Status="active"`, `ConsentGranted=true`, and a consent timestamp (`:359-377`). The same controller's details path (`:211-318`, queries `:246-307`) exposes profile, weight/day logs, scans, water, progress photos, meal plans, notes, appointments, and reports.

Impact: knowing or guessing a registered email lets staff/dietitians attach and read another person's protected health information without patient-initiated consent or an auditable approval step. This is a direct cross-tenant/privacy breach and a paid-clinic blocker.

Remediation: require a patient invitation/acceptance flow for every link; never set consent from a staff-entered email alone; enforce least-privilege fields by clinic role; deny details until consent and active status are verified; add authorization tests for every patient-data endpoint and log/review link attempts.

#### C-02 — Production schema can remain behind migrations and startup hides failure

Status: **Confirmed**  
Owner: backend, operations

Evidence: `Data/DbSeeder.cs:11-27` calls `db.Database.EnsureCreated()` rather than applying pending migrations. `Program.cs:157-171` invokes seeding on every startup and catches/logs all exceptions while allowing the application to continue. The repository contains a sequence of EF migrations through `20260623121245_AddAuditLogs`.

Impact: an existing production database will not receive new tables/columns; requests can fail at runtime or run with an incomplete security model, while deployment still appears healthy. A failed seed is not a readiness failure. This contradicts the deployment documents' required migration gate.

Remediation: run migrations in an explicit deployment job (or a tightly controlled, observable startup migration policy), make schema mismatch/readiness fail closed, separate reference-data seeding from schema creation, and alert on seed errors. Verify backup and rollback procedures in staging.

### High

#### H-01 — Unsafe food-photo upload accepts attacker-controlled extension/content

Status: **Confirmed**  
Owner: backend

Evidence: `Controllers/ScannerController.cs:124-156` trusts `IFormFile.ContentType`, uses `Path.GetExtension(photo.FileName)` (`:146`), and writes bytes directly below `wwwroot/uploads/food-scans` (`:152-155`). There is no magic-byte validation, safe generated extension, malware screening, or authenticated download endpoint.

Impact: an HTML/script payload can be stored under a static, same-origin URL; uploaded health images are also publicly addressable. The short filename suffix makes guessing/enumeration materially easier than a full random identifier.

Remediation: store outside web root or serve through an authorization endpoint, generate server-side names/extensions, validate decoded image signature and dimensions, set restrictive content-disposition/content-type, apply quotas/retention, and deny direct static access.

#### H-02 — Progress/profile images are public and insufficiently bounded

Status: **Confirmed** (public storage/profile validation); **Likely** (resource-exhaustion severity)  
Owner: backend, operations

Evidence: `Controllers/ProgressController.cs:58-100` validates MIME/size then ImageSharp-decodes and saves to `wwwroot/uploads/progress/{user.Id}` without a pre-decode pixel budget. `Controllers/ProfileController.cs:108-130` checks only filename extension and has no application size/content validation. All paths are beneath the static web root.

Impact: private body/profile photos can be disclosed by URL; malformed high-expansion images may consume memory/CPU; profile uploads can be oversized or non-image content and old files are not retired.

Remediation: common hardened image pipeline, pixel and request limits, quarantine/scanning, private object storage, authorization/short-lived URLs, retention/deletion, and orphan cleanup.

#### H-03 — Identity permits weak, unverifiable and brute-forceable accounts

Status: **Confirmed**  
Owner: backend, operations

Evidence: `Program.cs:60-70` sets minimum password length 6, without uppercase/non-alphanumeric requirements, and `RequireConfirmedEmail=false`. `Controllers/AccountController.cs:70` calls `PasswordSignInAsync(..., lockoutOnFailure:false)`; registration (`:102-116`) marks email confirmed and signs in immediately. The in-memory fixed-window limiter (`Program.cs:96-102`) is process-local and not a substitute for account lockout.

Impact: credential stuffing and takeover risk is high for a health-data application; disposable/unverified addresses cannot be reliably recovered or notified.

Remediation: enforce a modern password policy, verified email before sensitive use, Identity lockout with safe recovery, MFA for admins/clinic roles, distributed rate limiting behind a proxy, and auth telemetry/alerts.

#### H-04 — Clinic access resolver ignores consent and lifecycle status

Status: **Confirmed**  
Owner: backend

Evidence: `Services/ClinicPatientAccessContextService.cs:51-100` and clinic controllers (including `Areas/Clinic/Controllers/NotesController.cs`, `AppointmentsController.cs`, and `MealPlansController.cs`) resolve links with `activeOnly:false, requireConsent:false`. Existing `tests/MoodBite.Tests/ClinicPatientAccessContextServiceTests.cs:43-55` explicitly expects an inactive link to resolve.

Impact: revocation, discharge, or missing consent does not reliably stop clinic members from reaching notes, appointments, or meal plans. This compounds C-01 and makes incident response unreliable.

Remediation: centralize a fail-closed policy (`active && consent` by default), require an explicitly audited override for historical records, and add revocation/role-matrix tests.

#### H-05 — Health/profile data is sent to Gemini without product privacy controls

Status: **Confirmed**; contractual retention/residency is **Needs runtime verification**  
Owner: manager, operations, backend

Evidence: `Services/GeminiService.cs:245-307` sends age, sex, measurements, goals, calorie target, diet, allergens, conditions, preferences, budget, and cooking style. Chat context (`:441-455`) includes full name and health goals; vision sends uploaded image bytes (`:127-164`). No consent capture, minimization switch, retention/deletion control, provider-region policy, or data-processing audit was found in the implementation.

Impact: regulated/sensitive data may leave the system without a documented lawful basis, user choice, or contractual guarantees. This is a paid-production/privacy blocker even where the API call itself succeeds.

Remediation: obtain explicit feature consent, minimize/pseudonymize prompts, disable AI for opted-out users, document provider processing/region/retention, redact logs, define deletion/export, and obtain legal/privacy approval.

#### H-06 — Reverse-proxy forwarding is not configured

Status: **Likely**; **Needs runtime verification** in each hosting topology  
Owner: operations

Evidence: `Program.cs:140-155` configures HTTPS redirection/HSTS/static files but no `UseForwardedHeaders`. The rate-limit partition key (`:225-237`) uses `RemoteIpAddress`.

Impact: behind IIS/Nginx/Azure/load balancers, HTTPS detection may redirect-loop and all users may share the proxy IP for throttling/audit attribution.

Remediation: configure trusted forwarded headers before HTTPS/rate limiting, restrict trusted proxies/networks, and verify secure cookies, host filtering, and client-IP attribution in staging.

### Medium

#### M-01 — Stored DOM XSS risk in meal-plan history and export HTML

Status: **Likely** (history exploit path); export encoding defect **Confirmed**  
Owner: frontend, backend

Evidence: `Views/MealPlan/History.cshtml:122-147` parses stored JSON and interpolates fields into an `innerHTML` template (`:147`). `Controllers/ProgressController.cs:171-204` builds downloadable HTML with `user.FullName` and notes without HTML encoding.

Remediation: construct DOM nodes/text, validate AI JSON against a schema, encode every export field, and add hostile-content tests. Existing chat rendering uses `textContent` and is safer (`wwwroot/js/site.js:236-239`).

#### M-02 — Numeric/profile inputs lack robust range and finite-value validation

Status: **Confirmed**  
Owner: backend, tests/CI

Evidence: `Controllers/ScannerController.cs:276-307` accepts caller-supplied calories/macros without range/finite checks. `Controllers/ProfileController.cs:37-91` saves health values and computes targets without model validation. `Controllers/WeightController.cs:43-76` similarly lacks range validation.

Impact: negative/NaN/extreme values can corrupt adherence, reports, and recommendations.

Remediation: DTO/view-model data annotations plus explicit finite/range checks, database checks where practical, and property-based/boundary tests.

#### M-03 — Broad/unbounded text and JSON fields enable storage abuse and oversized AI prompts

Status: **Confirmed**  
Owner: backend

Evidence: several model fields (profile names/notes, plan JSON, recipe content, buddy messages) lack consistent maximum lengths; `BuddyController` accepts arbitrary receiver/message and `MealPlanController` AI edit instructions have no clear length cap.

Remediation: cap request and database lengths, validate JSON schema/size, paginate large histories, and rate-limit mutations.

#### M-04 — Audit writes are best-effort with no durable alerting

Status: **Confirmed**  
Owner: backend, operations

Evidence: `Services/AuditLogService.cs:79-116` catches write failures and logs a warning, allowing the business operation to succeed; sensitive metadata filtering is present (`:20-47`).

Impact: compliance/security events can be missing exactly during database stress or attack.

Remediation: transactional/outbox delivery, durable retry, health/alert metrics, retention policy, and periodic audit-integrity review.

#### M-05 — External-service resilience is incomplete

Status: **Confirmed**  
Owner: backend, operations

Evidence: `GeminiService.cs:67-123` retries selected statuses without backoff/circuit breaker/cancellation; vision has one model path (`:127-177`). `Services/EmailService.cs:66-107` has no queue/retry/delivery status and catches only selected exceptions. OpenFoodFacts/Gemini clients are configured in `Program.cs:122-134`.

Remediation: cancellation propagation, bounded exponential backoff, circuit breakers, idempotent queue workers, provider health metrics, and explicit user-visible degraded states.

#### M-06 — Localization is incomplete despite a sound RTL/theme base

Status: **Confirmed**  
Owner: frontend, backend

Evidence: `Services/TranslationService.cs:14-37` handles session/cookie language and RTL; `_Layout.cshtml:26-65` correctly emits `lang`/`dir`, and `wwwroot/css/site.css:195-196` has direction-specific fonts. However, controllers still contain user-facing literals (`Controllers/AccountController.cs:60,66,82,167-169`) and similar view text bypasses the translation dictionary.

Remediation: inventory all rendered strings, add paired Arabic/English keys, test language switching on authenticated/error paths, and verify long Arabic labels at mobile widths. Theme persistence exists in `wwwroot/js/site.js:7-24`; browser QA is still required.

#### M-07 — Automated coverage misses authorization and browser/security regressions

Status: **Confirmed**  
Owner: tests/CI

Evidence: 124 tests are concentrated in service tests, route smoke tests, and fallback tests. `tests/MoodBite.Tests/RouteSmokeTests.cs` does not exercise `PatientsController.LinkExisting`, consent revocation, IDOR matrices, CSRF, upload/static access, lockout/cookies, hostile HTML, or bilingual responsive rendering. Tests use EF InMemory rather than SQL Server migration/constraint behavior. No coverage threshold or CI workflow was found in the repository inventory.

Remediation: add SQL Server/Testcontainers migration tests, controller authorization matrices, upload/XSS/CSRF tests, localization snapshots, and CI coverage/security gates.

#### M-08 — Missing concurrency and abuse controls on mutable social/health records

Status: **Likely**  
Owner: backend

Evidence: no row-version/concurrency token was found in the model/context; `BuddyController` accepts arbitrary requests without an evident self/duplicate/spam policy, and multiple log mutations are last-write-wins.

Remediation: add optimistic concurrency, idempotency/unique constraints, mutation throttles, and abuse monitoring.

### Low

#### L-01 — Cookie/security defaults should be made explicit

Status: **Needs runtime verification**  
Owner: backend, operations

Evidence: `Program.cs:72-88` configures authentication/session lifetime and HttpOnly but does not explicitly set all Secure/SameSite/security-stamp options.

Remediation: set explicit production cookie policy, security-stamp validation, consent/essential-cookie rationale, and test over HTTPS and cross-site flows.

#### L-02 — Diet selection accepts an arbitrary slug

Status: **Confirmed**  
Owner: backend

Evidence: `Controllers/DietsController.cs:49-74` stores the submitted slug without first requiring an existing active diet.

Remediation: resolve against the database and reject unknown/inactive slugs.

#### L-03 — Production observability/runbook controls are documentation-only

Status: **Confirmed**  
Owner: operations

Evidence: `docs/DeploymentGuide.md` and `docs/ProductionReadiness.md` list backups, restore tests, centralized logs, alerts, retention, and health gates as prerequisites; no deployment workflow, backup job, monitoring configuration, or restore automation is present in the repository.

Remediation: implement platform-owned runbooks and evidence them in staging before launch.

## What was not confirmed

EF LINQ usage inspected in the main paths is parameterized; no confirmed SQL injection was found. Login and language return URLs use `Url.IsLocalUrl` (`Controllers/AccountController.cs:77`, `:230-232`), so no confirmed open redirect was found. Razor output is generally encoded, and chat replies use `textContent`; these areas still merit regression tests.

## Market-demo checklist

- Use a disposable local database and synthetic accounts/data only; keep demo seeding explicitly enabled only for that environment.
- Block or remove `LinkExisting` until patient-initiated invitation/consent is enforced; test ClinicOwner, Dietitian, Staff, and Patient separately.
- Do not upload real food, body, or profile photos; preferably disable upload features for the demo.
- Demonstrate algorithmic fallbacks with external AI/email unavailable and verify friendly error pages.
- Run Arabic/LTR and English/RTL smoke paths, dark/light theme, mobile widths, and clinic route smoke tests.
- Confirm no secrets, tokens, reset links, prompts, or medical notes appear in logs or generated exports.

## Paid-production checklist

- Remediate C-01/C-02 and H-01 through H-05; obtain security/privacy sign-off.
- Apply and verify EF migrations in staging; make readiness fail closed on schema/seed failure.
- Enforce verified email, lockout/MFA for privileged roles, distributed rate limiting, proxy forwarding, secure cookies, explicit host allowlist, and HTTPS.
- Move uploads to private storage with validated image processing, quotas, retention, deletion, and authorized delivery.
- Establish AI consent/minimization/provider DPA/retention/region controls; configure monitored email delivery and retries.
- Add SQL Server migration/constraint tests, authorization/IDOR/CSRF/XSS/upload tests, localization and responsive browser QA, CI coverage gates, dependency/update policy, backups, restore drills, monitoring, alerting, incident response, privacy notices, export/deletion, and audit retention.

## Recommended implementation and merge order

1. Backend: fix patient linking and central clinic consent/status enforcement (C-01, H-04); add authorization regression tests.
2. Backend: harden/private-store all uploads and validate numeric/text inputs (H-01, H-02, M-02, M-03).
3. Backend/operations: establish migration/readiness deployment, identity hardening, proxy/cookie/rate-limit policy (C-02, H-03, H-06, L-01).
4. Backend/manager/operations: approve AI privacy, retention, email, audit durability, backups, monitoring, and incident runbooks (H-05, M-04, M-05, L-03).
5. Frontend/backend: remove unsafe HTML construction and complete localization; perform RTL/LTR, theme, and responsive QA (M-01, M-06).
6. Tests/CI: add relational integration, security matrices, hostile-input tests, browser checks, and enforce gates (M-07, M-08).
7. Re-run the complete build/test/diff baseline, deploy to staging, execute the paid-production checklist, and obtain sign-off before merging to the release branch.

## Audit limitations

This audit used local repository tools only. No authenticated connector, browser automation, external scanner, live database, deployed environment, provider account, or production proxy was available; findings marked “Needs runtime verification” require staging validation.
