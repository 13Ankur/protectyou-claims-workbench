# ADR-003: Frontend Stack — Angular (Standalone Components + Signals + TypeScript)

- **Status:** Accepted *(Human Override — updated from initial React + Vite proposal)*
- **Date:** 2026-12-31

## Context
Claims adjusters spend hours inside a high-density operational workbench filtering caseloads, inspecting policy/reserve figures, updating claim statuses, uploading evidence, and messaging partner repairers. Because ProtectYou's production backend is being built by a separate team in an enterprise environment (.NET), predictable architecture, strong DI/service patterns, strict TypeScript typing, and first-class forms/HTTP handling matter greatly.

## Decision
Use **Angular (modern standalone components, Signals, strict TypeScript, Reactive Forms, and `HttpClient` interceptors)** in `frontend/`.

> **Override Note:** The initial draft architecture proposed React + Vite for minimal boilerplate. The engineering owner overrode that decision in favor of **Angular** to match standard enterprise .NET + Angular team conventions, leverage built-in dependency injection, typed Reactive Forms, and structured HTTP interceptors without assembling third-party libraries.

## Alternatives Considered
- **React + Vite:** Lighter initial setup and flexible ecosystem, but leaves HTTP interception, form validation, DI, and architecture conventions to ad-hoc library selection.
- **Next.js:** Server-side rendering and RSC add unnecessary complexity for an authenticated internal SPA workbench with no SEO requirement.
- **Blazor:** Shares C# models directly, but couples frontend delivery tightly to .NET teams and weakens the contract-first separation requested by the brief.

## State Management & Contract Approach
- **Signals + Service Store:** `ClaimsStoreService` manages caseload, filters, active claim, loading/error states, and optimistic concurrency conflict snapshots cleanly via Angular Signals (`signal`, `computed`, `effect`) without NgRx boilerplate.
- **Typed API Client + HTTP Interceptor:** A dedicated `ClaimsApiService` talks to `/api/...` (proxied locally via `proxy.conf.json` to ASP.NET Core), and an HTTP interceptor attaches `X-Correlation-Id`, enforces request timeouts (`timeout()`), and normalizes RFC 7807 `ProblemDetails` errors into structured `ApiError` objects.
- **Reactive Forms:** Reserve updates, status transitions, and repairer messages use Angular Reactive Forms with inline validation mirroring backend domain invariants.
