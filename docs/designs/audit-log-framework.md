# SharpAudit Framework

*   **Author:** Ahmed Mohammed Taha
*   **Status:** Implemented
*   **Date:** 2026-12-15

--------------------------------------------------------------------------------

## Overview

`SharpAudit` is a modular .NET 8 (LTS) audit logging library (compatible with .NET 8, .NET 9, and .NET 10 runtimes) for recording who did what, when, and what data changed inside an application. It captures one aggregated audit record per logical operation—combining HTTP request metadata, intercepted service method calls, and Entity Framework Core entity property diffs—using standard .NET, ASP.NET Core, and Entity Framework Core primitives.

## The Problem

General-purpose logging and telemetry libraries (`ILogger`, Serilog, OpenTelemetry) emit structured events and traces, but they do not assemble a single domain-level audit record correlating an ASP.NET Core HTTP caller, intercepted application-service arguments, and Entity Framework Core before/after property diffs without custom middleware, interceptors, and correlation code in every application.

Teams that want cohesive, structured auditing today either:
1. Adopt heavy, opinionated application frameworks with invasive startup, module, and DI restructuring requirements in standalone ASP.NET Core applications.
2. Re-implement ad-hoc `SaveChanges` overrides and middleware in each project, often missing ambient scope correlation, exception-only logging, or method-level opt-in/opt-out rules.

This library provides a standalone set of independently packable NuGet packages built on `Microsoft.Extensions.*`, ASP.NET Core, Entity Framework Core, and `Castle.Core` (for the optional service interception package).

## Goals

*   **Single Aggregated Record per Scope:** Group HTTP request details, service method calls, and EF Core entity changes under one `SharpAuditInfo` record per ambient `AsyncLocal` scope.
*   **Three Capture Channels:** Support ASP.NET Core HTTP request/endpoint auditing, EF Core entity change tracking (`Created`, `Updated`, `Deleted` with property old/new values), and application service method interception (`[Audited]`, `[DisableAuditing]`) inside or outside HTTP requests.
*   **Minimal Runtime Dependencies:** Depend only on .NET 8 BCL, `Microsoft.Extensions.*`, ASP.NET Core, Entity Framework Core, and `Castle.Core` (strictly inside `SharpAudit.Interception`).
*   **Configurable Policies:** Allow applications to configure global enable/disable, `IsEnabledForGetRequests`, `AlwaysLogOnException`, `IncludeQueryString`, entity-type selectors, and ignored property/type filters.
*   **Extensible Storage & Enrichment:** Expose `ISharpAuditStore` for persistence (with a built-in EF Core store and a default `ILogger` store) and `ISharpAuditContributor` for enriching records before saving.
*   **Automated Test Suite & Sample App:** Deliver unit tests, SQLite EF Core tests, and `WebApplicationFactory` HTTP integration tests alongside a SQLite-backed sample Web API.

## Non-Goals

*   **No External Message Brokers or Third-Party Sinks:** Kafka, RabbitMQ, Serilog, and OpenTelemetry sinks are out of scope for the initial build; `ISharpAuditStore` provides the extension point for adding them later.
*   **No Library UI Dashboard or Query API:** Administrative UIs, retention cleanup jobs, and reporting endpoints are out of scope for the published library packages (the sample app includes a minimal `GET /audit-logs` demo endpoint solely to inspect captured logs).
*   **No `.NET Standard 2.0` Multi-Targeting:** Target `net8.0` (LTS) only, which runs natively on .NET 8, .NET 9, and .NET 10 applications.
*   **No Docker / External DB Test Containers:** Automated verification uses SQLite.

## Open Questions

None.

## Critical User Journeys (CUJs)

### CUJ 1: Auditing an HTTP Request That Invokes Services and Mutates Entities

*   **Given:** An ASP.NET Core application configured with `AddAuditLogging()`, `AddAuditLoggingAspNetCore()`, `AddAuditLoggingEntityFrameworkCore(...)`, `AddAuditedScoped<IProductService, ProductService>()`, `UseAuditLogging()`, and a `DbContext` configured with `UseAuditLogging(serviceProvider)`.
*   **When (Success):** A client sends a `POST` request to an endpoint that calls an intercepted service method, creates or updates a tracked entity, and returns `200 OK` / `201 Created`.
*   **Then (Success):** One `SharpAuditInfo` record is persisted via `ISharpAuditStore` containing HTTP method, URL, status code, duration, user/client metadata, the `SharpAuditActionInfo` from the service call, and `EntityChangeInfo` entries with resolved `EntityId` and old/new property values.
*   **When (Unhandled Exception):** The same `POST` request throws an unhandled exception before or during `SaveChangesAsync`.
*   **Then (Unhandled Exception):** One `SharpAuditInfo` record is persisted with the exception text, a normalized `500` status code (when no response started), and zero false `EntityChangeInfo` entries from failed saves; the exception still propagates to ASP.NET Core's exception handler.

### CUJ 2: Auditing Non-HTTP Service Calls (Background Jobs or Direct Calls)

*   **Given:** A service registered with audit interception and decorated with `[Audited]` (or a method decorated with `[Audited]`), invoked outside an HTTP request.
*   **When (Without Explicit Scope):** The caller invokes the service method directly without calling `IAuditingManager.BeginScope()`.
*   **Then (Without Explicit Scope):** `AuditingInterceptor` creates a local ambient scope, records one `SharpAuditInfo` containing the `SharpAuditActionInfo` (service name, method name, redacted parameters, duration) and any exception, and persists it when the call completes.
*   **When (Inside Explicit Scope):** The caller invokes multiple intercepted service methods and `SaveChangesAsync()` inside an explicit `await using var handle = auditingManager.BeginScope()`.
*   **Then (Inside Explicit Scope):** Nested calls reuse the active ambient scope, aggregating all `SharpAuditActionInfo` and `EntityChangeInfo` entries into one `SharpAuditInfo` persisted once when the outermost handle calls `SaveAsync()`.

### CUJ 3: Opting Out Sensitive Endpoints, Types, or Properties

*   **Given:** An endpoint, service, parameter, entity, or property decorated with `[DisableAuditing]` or excluded via `AuditingOptions` (such as `GET` requests when `IsEnabledForGetRequests = false`, or properties/parameters matching `SensitivePropertyNames`).
*   **When:** The request executes, the service method runs, or the entity is saved.
*   **Then:** Excluded endpoints/methods are not persisted unless `AlwaysLogOnException == true` and an unhandled exception occurs; `[DisableAuditing]` members and parameters are omitted; properties and parameters matching `SensitivePropertyNames` are redacted to `"***"`.

### CUJ 4: Custom Enrichment, Custom Storage, and Fault Isolation

*   **Given:** An application that registers a custom `ISharpAuditContributor` and a custom `ISharpAuditStore` with `ThrowOnSaveError = false` (default).
*   **When:** An audited operation completes and the custom `ISharpAuditContributor` adds a key to `ExtraProperties`, after which `ISharpAuditStore.SaveAsync` succeeds (or throws an exception).
*   **Then:** When the store succeeds, the persisted `SharpAuditInfo` includes the contributed `ExtraProperties`. When the store throws, `AuditingManager` logs the failure via `ILogger` and does not fail the caller's business request.

## Technical Plan (Architecture)

### 1. Package and Project Structure

The solution is split into five library projects with unidirectional dependencies on `SharpAudit.Abstractions` so applications only reference the channels they need:

```text
SharpAudit.Abstractions
   ▲
   ├── SharpAudit.Core (depends on Abstractions)
   ├── SharpAudit.AspNetCore (depends on Abstractions)
   ├── SharpAudit.EntityFrameworkCore (depends on Abstractions)
   └── SharpAudit.Interception (depends on Abstractions + Castle.Core)
```

*   `SharpAudit.Abstractions`: Contracts, attributes (`[Audited]`, `[DisableAuditing]`), options (`AuditingOptions`), and DTOs (`SharpAuditInfo`, `SharpAuditActionInfo`, `EntityChangeInfo`, `EntityPropertyChangeInfo`). Depends only on `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Options`.
*   `SharpAudit.Core`: `AuditingManager`, immutable `AsyncLocal` ambient scope provider, `AuditingPolicy` (eligibility and save decisions), `AuditSerializer` (JSON serialization, redaction, truncation), `LoggerSharpAuditStore`, and `NullAuditUserProvider`.
*   `SharpAudit.AspNetCore`: `AuditLoggingMiddleware`, `HttpContextAuditUserProvider`, ASP.NET Core `IgnoredTypes` registration (`IFormFile`, `IFormFileCollection`, `HttpContext`), and endpoint metadata inspection.
*   `SharpAudit.EntityFrameworkCore`: `AuditingSaveChangesInterceptor` for entity change capture, dedicated interceptor-free `SharpAuditDbContext`, `ModelBuilder.ConfigureAuditLogging()` schema helper, and `EfCoreSharpAuditStore`.
*   `SharpAudit.Interception`: `Castle.Core` `ProxyGenerator` singleton integration, `AuditingInterceptor` (sync, `Task`, `Task<T>`, `ValueTask`, `ValueTask<T>`), and explicit `IServiceCollection` registration helpers (`AddAuditedScoped`, `AddAuditedTransient`, `AddAuditedSingleton` for both interface and concrete-class registrations).

### 2. Request and Scope Data Flow

```text
HTTP Request / Direct Call
        │
        ▼
[AuditLoggingMiddleware] (or explicit IAuditingManager.BeginScope)
        │  Creates SharpAuditScope (immutable AsyncLocal<ScopeNode?>) with SharpAuditInfo
        │  Snapshots ordered Endpoint.Metadata ([Audited] / [DisableAuditing])
        ▼
[AuditingInterceptor (Castle.Core)]
        │  Reuses ambient scope (or creates local scope if none)
        │  Appends SharpAuditActionInfo (service, method, redacted params, duration)
        ▼
[DbContext.SaveChanges / SaveChangesAsync]
        │  AuditingSaveChangesInterceptor (ConditionalWeakTable<DbContext, ...>):
        │   1. SavingChanges: snapshots Added/Modified/Deleted entries & old/new values
        │   2. SavedChanges: resolves DB-generated EntityId & appends EntityChangeInfo
        │   3. SaveChangesFailed: clears pending snapshot without emitting changes
        ▼
[Outermost Handle SaveAsync()]
        │  1. Snapshots/freezes SharpAuditInfo under per-scope lock
        │  2. Runs ISharpAuditContributor.ContributeAsync(...)
        │  3. Evaluates IAuditingPolicy.ShouldSaveSharpAudit(scope)
        │  4. Persists SharpAuditInfo via ISharpAuditStore.SaveAsync(log, CancellationToken.None)
```

### 3. Core Data Model (`SharpAudit.Abstractions`)

*   `SharpAuditInfo`: `Id` (`Guid`), `ApplicationName` (`string?`), `UserId` (`string?`), `UserName` (`string?`), `TenantId` (`string?`), `ExecutionTime` (`DateTimeOffset`), `ExecutionDuration` (`long`, ms), `ClientIpAddress` (`string?`), `BrowserInfo` (`string?`), `HttpMethod` (`string?`), `Url` (`string?`), `HttpStatusCode` (`int?`), `CorrelationId` (`string?`), `Comments` (`List<string>`), `Exceptions` (`List<string>`), `Actions` (`List<SharpAuditActionInfo>`), `EntityChanges` (`List<EntityChangeInfo>`), and `ExtraProperties` (`Dictionary<string, object?>`).
*   `SharpAuditActionInfo`: `ServiceName` (`string`), `MethodName` (`string`), `Parameters` (`string`), `ExecutionTime` (`DateTimeOffset`), `ExecutionDuration` (`long`, ms), and `ExtraProperties` (`Dictionary<string, object?>`).
*   `EntityChangeInfo`: `ChangeTime` (`DateTimeOffset`), `ChangeType` (`EntityChangeType`: `Created`, `Updated`, `Deleted`), `EntityId` (`string`), `EntityTypeFullName` (`string`), `PropertyChanges` (`List<EntityPropertyChangeInfo>`), and `ExtraProperties` (`Dictionary<string, object?>`).
*   `EntityPropertyChangeInfo`: `PropertyName` (`string`), `PropertyTypeFullName` (`string`), `OriginalValue` (`string?`), and `NewValue` (`string?`).

### 4. Scope Lifecycle, Concurrency, and Save Policy (`SharpAudit.Core`)

*   **Immutable `AsyncLocal` Scope & Reuse Semantics:** `AsyncLocalSharpAuditScopeProvider` stores an immutable `ScopeNode` (`ISharpAuditScope Scope`, `ScopeNode? Parent`) in `AsyncLocal<ScopeNode?>` so forked `ExecutionContext`s never corrupt each other. Calling `IAuditingManager.BeginScope()` **reuses** the active ambient `ISharpAuditScope` if one already exists (returning a no-op `ISharpAuditSaveHandle` whose `SaveAsync()` and `Dispose()` do nothing). Only the outermost `BeginScope()` creates a new `SharpAuditInfo` and owns persistence.
*   **Thread-Safe Appends & Disposal:** `ISharpAuditScope` exposes thread-safe helper methods (`AddAction`, `AddEntityChange`, `AddException`, `SetExtraProperty`) guarded by a per-scope `lock` so concurrent `Task.WhenAll` fan-out within one scope cannot corrupt `SharpAuditInfo` lists or dictionaries. `AddException(Exception)` tracks recorded exception references in a per-scope `HashSet<Exception>` to prevent double-recording when a proxied service throws inside an HTTP request.
*   **Async Save Contract:** `ISharpAuditSaveHandle` implements `IAsyncDisposable` and `IDisposable`. `SaveAsync(CancellationToken)` is **idempotent** (subsequent calls are no-ops), snapshots/freezes the scope under its lock, executes contributors, checks `ShouldSaveSharpAudit`, and calls `ISharpAuditStore.SaveAsync(log, CancellationToken.None)`. `DisposeAsync()` restores the parent scope node without double-saving if `SaveAsync()` already ran (or calls `SaveAsync()` if unsaved). Synchronous `Dispose()` **only** restores the parent scope node and never blocks on `SaveAsync()`.
*   **Single-Phase Contributors & Deterministic Save Precedence:**
    1. All registered `ISharpAuditContributor` instances execute `ContributeAsync(SharpAuditContributionContext, CancellationToken)` before save evaluation.
    2. `IAuditingPolicy.ShouldSaveSharpAudit(ISharpAuditScope scope)` (reading injected `IOptions<AuditingOptions>`) evaluates in strict order:
       1. If `!options.IsEnabled` -> **skip** (global kill switch always wins).
       2. If `log.Exceptions.Count > 0 && options.AlwaysLogOnException` -> **save**.
       3. If `scope.IsAuditingDisabled` -> **skip**.
       4. If `scope.IsHttpRequest && string.Equals(log.HttpMethod, "GET", OrdinalIgnoreCase) && !options.IsEnabledForGetRequests && !scope.IsAuditingForced && log.EntityChanges.Count == 0` -> **skip**.
       5. If `!options.SaveEmptyLogs && !scope.IsHttpRequest && log.Actions.Count == 0 && log.EntityChanges.Count == 0 && log.Exceptions.Count == 0` -> **skip** (non-GET HTTP requests are preserved even when they invoke no proxied service or EF Core write).
       6. Otherwise -> **save**.
    3. Errors during contributor execution, policy evaluation, or persistence in `ISharpAuditStore.SaveAsync` are caught and logged via `ILogger` when `ThrowOnSaveError == false` (default), or rethrown when `ThrowOnSaveError == true`.

### 5. ASP.NET Core Integration (`SharpAudit.AspNetCore`)

*   `AddAuditLoggingAspNetCore()` calls `AddHttpContextAccessor()`, registers `HttpContextAuditUserProvider` via `services.Replace(...)` for `IAuditUserProvider`, and registers an `IConfigureOptions<AuditingOptions>` that adds `typeof(IFormFile)`, `typeof(IFormFileCollection)`, and `typeof(HttpContext)` to `AuditingOptions.IgnoredTypes`.
*   `AuditLoggingMiddleware` runs after `UseRouting()` and `UseAuthentication()` (and inside `UseExceptionHandler()`). If `!options.IsEnabled`, it delegates directly to `_next(context)`.
*   Before invoking `_next(context)`, the middleware snapshots `context.GetEndpoint()?.Metadata` in order (the last matching `[Audited]` or `[DisableAuditing]` attribute wins so action attributes override controller attributes) and records `IsAuditingDisabled` / `IsAuditingForced` and `IsHttpRequest = true` on `ISharpAuditScope`.
*   Captures `HttpMethod`, `Path` (appending query string only when `AuditingOptions.IncludeQueryString == true`, redacting keys matching `SensitivePropertyNames` to `"***"`), `Connection.RemoteIpAddress?.ToString()`, `User-Agent` (truncated to `MaxBrowserInfoLength`), `CorrelationId` (`X-Correlation-Id` header fallback to `Activity.Current?.TraceId` fallback to `context.TraceIdentifier`), and user claims directly from `context.User` (`ClaimTypes.NameIdentifier`, `ClaimTypes.Name`, `"tenant_id"`).
*   Wraps `await _next(context)` in `try/catch/finally`:
    *   In `catch (Exception ex)`: calls `scope.AddException(ex)` and rethrows.
    *   In `finally`: inspects `context.Features.Get<IExceptionHandlerFeature>()?.Error` (adding it if present and not already recorded), sets `HttpStatusCode = (!context.Response.HasStarted && scope.Log.Exceptions.Count > 0 && context.Response.StatusCode == 200) ? 500 : context.Response.StatusCode`, sets `ExecutionDuration`, and calls `await handle.SaveAsync(CancellationToken.None)`.

### 6. EF Core Change Tracking & Persistence (`SharpAudit.EntityFrameworkCore`)

*   **Change Capture (`AuditingSaveChangesInterceptor`):**
    *   Registered as a `Singleton` and attached to any business `DbContext` via `optionsBuilder.UseAuditLogging(serviceProvider)` (which calls `optionsBuilder.AddInterceptors(sp.GetRequiredService<AuditingSaveChangesInterceptor>())`).
    *   If `IAuditingManager.Current` is `null` or `!options.IsEnabled`, all interceptor hooks are immediate no-ops.
    *   Holds pending `(EntityEntry, EntityChangeInfo)` snapshots in a `ConditionalWeakTable<DbContext, List<PendingEntityChange>>` keyed by `eventData.Context` (avoiding `AsyncLocal` state loss across `await SavingChangesAsync`).
    *   In `SavingChanges` / `SavingChangesAsync`: iterates `eventData.Context.ChangeTracker.Entries()`, excludes built-in `SharpAudit*Record` entity types (preventing recursion when `ConfigureAuditLogging()` is used on a shared `DbContext`), checks `IAuditingPolicy.ShouldAuditEntity(entityType)` (`[DisableAuditing]` excludes; `[Audited]` includes; otherwise audited when `EntityHistorySelectors` is empty or any selector returns `true`), and maps `EntityState.Added -> Created`, `Modified -> Updated`, `Deleted -> Deleted`:
        *   `Created`: records all non-ignored properties with `OriginalValue = null` and `NewValue = serialized current` (storing temporary key property references so `SavedChanges` updates them after DB generation).
        *   `Updated`: records only properties with `IsModified == true` and `!Equals(OriginalValue, CurrentValue)` (preventing false diffs on disconnected `DbContext.Update()`); if no audited properties changed (`PropertyChanges.Count == 0`), the `Updated` entry is omitted.
        *   `Deleted`: records all non-ignored properties with `OriginalValue = serialized original` and `NewValue = null`.
        *   Properties marked `[DisableAuditing]` are omitted; properties matching `SensitivePropertyNames` (case-insensitive substring) have their recorded values replaced with `"***"` (`NewValue` on `Created`, both `OriginalValue` and `NewValue` on `Updated`, and `OriginalValue` on `Deleted`); `byte[]` properties are ignored by default.
    *   In `SavedChanges` / `SavedChangesAsync`: resolves final primary keys (single key `value.ToString()`, composite key `"Key1=Val1,Key2=Val2"`), refreshes any `property.IsTemporary` values recorded in `PropertyChanges`, appends each `EntityChangeInfo` to `IAuditingManager.Current` via `AddEntityChange`, and removes the `DbContext` entry from the `ConditionalWeakTable`.
    *   In `SaveChangesFailed` / `SaveChangesFailedAsync`: removes the `DbContext` entry from the `ConditionalWeakTable` without emitting false changes.
*   **Dedicated EF Core Store (`EfCoreSharpAuditStore`):**
    *   Persists to a dedicated, interceptor-free `SharpAuditDbContext` resolved via `IDbContextFactory<SharpAuditDbContext>` (registered by `AddAuditLoggingEntityFrameworkCore(Action<DbContextOptionsBuilder>)`, which replaces `ISharpAuditStore` via `services.Replace(...)`).
    *   Executes inside `new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled)` with `CancellationToken.None` so aborted business transactions or `HttpContext.RequestAborted` cannot cancel error audit writes, and business interceptors/query filters never execute on audit writes.
    *   Also exposes `modelBuilder.ConfigureAuditLogging()` for teams that want to include the audit tables in their primary EF Core migrations.

### 7. Service Method Interception (`SharpAudit.Interception`)

*   Registers a single shared `Castle.DynamicProxy.ProxyGenerator` as `Singleton` and `AuditingInterceptor` as `Singleton` (exposed via `AddAuditLoggingInterception()` and invoked automatically by every `AddAudited*` helper).
*   Provides six explicit DI registration helpers: `AddAuditedScoped/Transient/Singleton<TService, TImpl>()` (interface proxies via `CreateInterfaceProxyWithTarget`) and `AddAuditedScoped/Transient/Singleton<TService>()` (concrete-class proxies via `CreateClassProxy` with DI-resolved constructor arguments from the highest-arity greedy matching constructor). Inner target instances are resolved from `IServiceProvider` so DI manages `IDisposable` / `IAsyncDisposable` lifetimes.
*   `AuditingInterceptor.Intercept(IInvocation)` evaluates `IAuditingPolicy.ShouldAuditMethod(invocation.MethodInvocationTarget ?? invocation.Method, invocation.TargetType)`:
    *   Precedence: method attribute > class attribute, and implementation attribute (`MethodInvocationTarget`) > interface attribute (`Method`). `[DisableAuditing]` disables; `[Audited]` enables; otherwise falls back to `AuditingOptions.DefaultAuditServiceMethods`.
*   Handles synchronous methods, `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>` via non-blocking async continuation wrappers.
*   **Standalone Scope Isolation:** When no ambient scope exists, `AuditingInterceptor` begins a local scope before `invocation.Proceed()`. For async return types, it captures the `ISharpAuditSaveHandle`, restores the caller's ambient `AsyncLocal` node synchronously right after `invocation.Proceed()` (preventing `Task.WhenAll` scope bleed), and awaits `handle.SaveAsync(CancellationToken.None)` inside the continuation. For synchronous methods with a local scope, it calls `handle.SaveAsync(CancellationToken.None).GetAwaiter().GetResult()` in `finally` (documented narrow sync-entry fallback).
*   Serializes arguments via `IAuditSerializer.SerializeParameters(methodInfo, invocation.Arguments)`: omits `[DisableAuditing]` parameters/properties, redacts `SensitivePropertyNames` (case-insensitive substring, including keys in string-keyed dictionaries) to `"***"`, skips `AuditingOptions.IgnoredTypes` (`CancellationToken`, `Stream`, `byte[]`, `Delegate`, plus ASP.NET Core types added by `AddAuditLoggingAspNetCore`, converting polymorphic ignored runtime values to `null`), uses `ReferenceHandler.IgnoreCycles` and `MaxDepth = 8` (falling back to `"{}"` on `JsonException`/`NotSupportedException`), returns raw truncated strings in `SerializeValue(...)`, and truncates to `MaxParametersLength` / `MaxPropertyValueLength`.

## Alternatives Considered

### Alternative A: `System.Reflection.DispatchProxy` for Service Interception

*   **Pros:** Built into the .NET BCL with zero external NuGet dependencies; compatible with IL trimming and Native AOT without runtime code generation.
*   **Cons:** Can only wrap services registered by interface; concrete class registrations without interfaces cannot be intercepted.
*   **Reason for Rejection:** `Castle.Core` `DynamicProxy` supports both interface-based services and `virtual` methods on concrete classes.

### Alternative B: Inherited `AuditingDbContext` Base Class Instead of `SaveChangesInterceptor`

*   **Pros:** Direct override of `SaveChanges` / `SaveChangesAsync` without configuring `AddInterceptors(...)` on `DbContextOptionsBuilder`.
*   **Cons:** Forces consuming applications to change their `DbContext` base class, which conflicts with `IdentityDbContext` or existing custom base `DbContext` classes.
*   **Reason for Rejection:** `SaveChangesInterceptor` attaches to any existing `DbContext` without inheritance changes.

### Alternative C: `ILogger`-Only Output Without a Built-In EF Core Store

*   **Pros:** Eliminates EF Core entity mappings, `SharpAuditRecord` tables, and separate-context persistence handling.
*   **Cons:** Forces every consuming application to build its own structured storage and property-diff tables.
*   **Reason for Rejection:** Shipping `EfCoreSharpAuditStore` behind `ISharpAuditStore` provides a relational persistence path out of the box while keeping `ISharpAuditStore` swappable.

### Alternative D: Asynchronous Buffered Queue (`Channel<SharpAuditInfo>` + `BackgroundService`)

*   **Pros:** Moves audit persistence latency off the HTTP request critical path and absorbs burst traffic.
*   **Cons:** Risks losing queued audit logs on process crash/OOM, adds graceful-shutdown draining and backpressure complexity, and complicates integration test determinism.
*   **Reason for Rejection:** Direct async persistence via `ISharpAuditStore.SaveAsync` keeps durability deterministic and simple; applications needing buffered writes can wrap `ISharpAuditStore` with a custom queued decorator.

### Alternative E: Roslyn Source Generators / .NET Interceptors

*   **Pros:** Zero runtime reflection-emit overhead and full Native AOT compatibility; can intercept non-`virtual` methods at compile time.
*   **Cons:** High implementation and maintenance complexity for analyzer/generator diagnostics, incremental build caching, and IDE tooling.
*   **Reason for Rejection:** `Castle.Core` `DynamicProxy` delivers interface and virtual-method interception with far less maintenance surface.

### Alternative F: Same-Transaction Atomic Persistence Instead of Dedicated `SharpAuditDbContext`

*   **Pros:** Guarantees atomic consistency between business writes and audit logs (no phantom logs on explicit rollback).
*   **Cons:** Rolls back error audit logs when a business transaction fails (breaking `AlwaysLogOnException`) and couples audit writes to business `DbContext` interceptors and query filters.
*   **Reason for Rejection:** A dedicated `SharpAuditDbContext` ensures failed business requests still record error audit logs while avoiding interceptor re-entrancy.

## Risks, Limits & Mitigations

| Risk / Limit | Impact | Mitigation |
| :--- | :--- | :--- |
| **Explicit-transaction rollback after `SaveChangesAsync`** | If application code calls `BeginTransactionAsync()`, calls `SaveChangesAsync()`, and later calls `RollbackAsync()`, `SavedChangesAsync` has already appended `EntityChangeInfo` to the scope. | Documented limitation: `AuditingSaveChangesInterceptor` tracks `SaveChanges` commits rather than two-phase transaction commits. Applications using explicit manual transactions can clear/annotate `IAuditingManager.Current.Log` on rollback. |
| **EF Core `ExecuteUpdate` / `ExecuteDelete` bulk operations** | EF Core 8 bulk APIs bypass `ChangeTracker` and `SaveChangesInterceptor`, so no `EntityChangeInfo` is generated. | Documented limitation in `README.md`; service method interception still captures the invoking method and arguments. |
| **`Castle.Core` proxy blind spots** | Non-`virtual` methods on concrete classes, `sealed` classes, and `this.OtherMethod()` self-calls bypass interception silently. | Documented in `README.md`; prefer interface-based registrations (`AddAuditedScoped<IService, Impl>`) where possible. |
| **Synchronous persistence latency under DB outage** | Because `SaveAsync()` runs in `AuditLoggingMiddleware`'s `finally` block, a slow or unreachable audit database adds connection/command timeout latency to requests. | `ThrowOnSaveError = false` isolates failures from callers; `ISharpAuditStore` is swappable for a buffered decorator or external sink in high-throughput deployments. |
| **Unbounded payload size / memory growth** | Large DTO graphs, circular references, binary `byte[]` properties, or long stack traces can bloat RAM or exceed DB column limits. | Built-in `AuditSerializer` limits: `ReferenceHandler.IgnoreCycles`, `MaxDepth = 8`, `byte[]`/`Stream`/`CancellationToken`/`Delegate` excluded by default, and deterministic truncation (`...[truncated]`) aligned to DB column lengths (`MaxParametersLength = 4096`, `MaxPropertyValueLength = 2048`, `MaxExceptionsLength = 4096`, `MaxUrlLength = 2048`, `MaxBrowserInfoLength = 512`). |
| **Substring-based PII redaction limits** | Case-insensitive substring matching (`password`, `secret`, `token`, `apikey`, `authorization`, `privatekey`, `connectionstring`, `cookie`) may miss domain-specific PII (e.g., SSN/IBAN) or over-redact benign fields containing those substrings. | `AuditingOptions.SensitivePropertyNames` is configurable, and `[DisableAuditing]` provides exact per-property/parameter omission. |

## Detailed Implementation Plan

### Public Contracts, Options Defaults, & Relational Schema

#### Core Interfaces (`src/SharpAudit.Abstractions/Contracts/`)

```csharp
public interface ISharpAuditScope
{
    SharpAuditInfo Log { get; }
    bool IsHttpRequest { get; set; }
    bool IsAuditingDisabled { get; set; }
    bool IsAuditingForced { get; set; }
    void AddAction(SharpAuditActionInfo action);
    void AddEntityChange(EntityChangeInfo entityChange);
    void AddException(Exception exception);
    void SetExtraProperty(string key, object? value);
}

public interface ISharpAuditSaveHandle : IAsyncDisposable, IDisposable
{
    ISharpAuditScope Scope { get; }
    Task SaveAsync(CancellationToken cancellationToken = default);
}

public interface IAuditingManager
{
    ISharpAuditScope? Current { get; }
    ISharpAuditSaveHandle BeginScope();
}

public interface IAuditingPolicy
{
    bool ShouldAuditMethod(MethodInfo methodInfo, Type? targetType = null);
    bool ShouldAuditEntity(Type entityType);
    bool ShouldSaveSharpAudit(ISharpAuditScope scope);
}

public interface IAuditSerializer
{
    string SerializeParameters(MethodInfo methodInfo, object?[] arguments);
    string? SerializeValue(object? value, string? propertyName = null);
    bool IsSensitiveName(string name);
}

public interface ISharpAuditStore
{
    Task SaveAsync(SharpAuditInfo SharpAudit, CancellationToken cancellationToken = default);
}

public sealed record SharpAuditContributionContext(SharpAuditInfo SharpAudit, IServiceProvider ServiceProvider);

public interface ISharpAuditContributor
{
    Task ContributeAsync(SharpAuditContributionContext context, CancellationToken cancellationToken = default);
}

public sealed record AuditUserInfo(string? UserId, string? UserName, string? TenantId);

public interface IAuditUserProvider
{
    AuditUserInfo GetCurrentUser();
}
```

#### `AuditingOptions` Defaults

| Property | Type | Default |
| :--- | :--- | :--- |
| `IsEnabled` | `bool` | `true` |
| `ApplicationName` | `string?` | `null` |
| `IsEnabledForGetRequests` | `bool` | `false` |
| `AlwaysLogOnException` | `bool` | `true` |
| `SaveEmptyLogs` | `bool` | `false` |
| `ThrowOnSaveError` | `bool` | `false` |
| `DefaultAuditServiceMethods` | `bool` | `true` |
| `IncludeQueryString` | `bool` | `false` |
| `MaxUrlLength` | `int` | `2048` |
| `MaxBrowserInfoLength` | `int` | `512` |
| `MaxParametersLength` | `int` | `4096` |
| `MaxPropertyValueLength` | `int` | `2048` |
| `MaxExceptionsLength` | `int` | `4096` |
| `IgnoredTypes` | `HashSet<Type>` | `{ CancellationToken, Stream, byte[], Delegate }` |
| `SensitivePropertyNames` | `HashSet<string>` (OrdinalIgnoreCase) | `{ "password", "secret", "token", "apikey", "authorization", "privatekey", "connectionstring", "cookie" }` |
| `EntityHistorySelectors` | `List<Func<Type, bool>>` | `[]` (empty = opt-out; non-empty = opt-in) |

#### Relational Schema (`SharpAudit.EntityFrameworkCore`)

| Table | Primary Key | Foreign Key (Cascade Delete) | Key Columns & Max Lengths | Indexes |
| :--- | :--- | :--- | :--- | :--- |
| `AuditLogs` | `Id` (`Guid`) | — | `ApplicationName` (128), `UserId` (128), `UserName` (256), `TenantId` (128), `ExecutionTime` (`DateTimeOffset`), `ExecutionDuration` (`long`), `ClientIpAddress` (64), `BrowserInfo` (512), `HttpMethod` (16), `Url` (2048), `HttpStatusCode` (`int?`), `CorrelationId` (128), `Comments` (JSON, 2048), `Exceptions` (JSON, 4096), `ExtraProperties` (JSON, 4096) | `ExecutionTime`, `UserId`, `CorrelationId` |
| `AuditLogActions` | `Id` (`Guid`) | `AuditLogId` -> `AuditLogs.Id` | `ServiceName` (256), `MethodName` (128), `Parameters` (4096), `ExecutionTime` (`DateTimeOffset`), `ExecutionDuration` (`long`), `ExtraProperties` (JSON, 4096) | `AuditLogId` |
| `AuditLogEntityChanges` | `Id` (`Guid`) | `AuditLogId` -> `AuditLogs.Id` | `ChangeTime` (`DateTimeOffset`), `ChangeType` (`byte`), `EntityId` (128), `EntityTypeFullName` (256), `ExtraProperties` (JSON, 4096) | `AuditLogId`, `(EntityTypeFullName, EntityId)` |
| `AuditLogEntityPropertyChanges` | `Id` (`Guid`) | `EntityChangeId` -> `AuditLogEntityChanges.Id` | `PropertyName` (128), `PropertyTypeFullName` (256), `OriginalValue` (2048), `NewValue` (2048) | `EntityChangeId` |

---

### Phase 1: Solution Setup, `SharpAudit.Abstractions`, `SharpAudit.Core`, & Core Unit Tests

#### Files to Create

1. `Directory.Build.props` — Shared `<TargetFramework>net8.0</TargetFramework>`, `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `<TreatWarningsAsErrors>false</TreatWarningsAsErrors>`.
2. `src/Directory.Build.props` — Imports parent `Directory.Build.props` and sets `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` for all published libraries.
3. `SharpAudit.sln` — Solution registering `SharpAudit.Abstractions`, `SharpAudit.Core`, and `SharpAudit.Tests` (extended in Phases 2–4).
4. `src/SharpAudit.Abstractions/SharpAudit.Abstractions.csproj` — Packages: `Microsoft.Extensions.DependencyInjection.Abstractions` (`8.0.2`), `Microsoft.Extensions.Options` (`8.0.2`).
5. `src/SharpAudit.Abstractions/Attributes/AuditedAttribute.cs` — `AttributeTargets.Class | Method | Property`, `AllowMultiple = false`, `Inherited = true`.
6. `src/SharpAudit.Abstractions/Attributes/DisableAuditingAttribute.cs` — `AttributeTargets.Class | Method | Property | Parameter`, `AllowMultiple = false`, `Inherited = true`.
7. `src/SharpAudit.Abstractions/Models/EntityChangeType.cs` — Enum `{ Created = 0, Updated = 1, Deleted = 2 }`.
8. `src/SharpAudit.Abstractions/Models/EntityPropertyChangeInfo.cs` — Property change DTO.
9. `src/SharpAudit.Abstractions/Models/EntityChangeInfo.cs` — Entity change DTO.
10. `src/SharpAudit.Abstractions/Models/SharpAuditActionInfo.cs` — Action invocation DTO.
11. `src/SharpAudit.Abstractions/Models/SharpAuditInfo.cs` — Top-level audit log DTO.
12. `src/SharpAudit.Abstractions/Options/AuditingOptions.cs` — Options class with defaults listed above.
13. `src/SharpAudit.Abstractions/Contracts/ISharpAuditScope.cs`
14. `src/SharpAudit.Abstractions/Contracts/ISharpAuditSaveHandle.cs`
15. `src/SharpAudit.Abstractions/Contracts/IAuditingManager.cs`
16. `src/SharpAudit.Abstractions/Contracts/IAuditingPolicy.cs`
17. `src/SharpAudit.Abstractions/Contracts/IAuditSerializer.cs`
18. `src/SharpAudit.Abstractions/Contracts/ISharpAuditStore.cs`
19. `src/SharpAudit.Abstractions/Contracts/ISharpAuditContributor.cs` (includes `SharpAuditContributionContext`)
20. `src/SharpAudit.Abstractions/Contracts/IAuditUserProvider.cs` (includes `AuditUserInfo`)
21. `src/SharpAudit.Core/SharpAudit.Core.csproj` — ProjectReference: `SharpAudit.Abstractions`; Packages: `Microsoft.Extensions.Logging.Abstractions` (`8.0.2`), `Microsoft.Extensions.Options` (`8.0.2`). (`System.Text.Json` is built into `net8.0`.)
22. `src/SharpAudit.Core/Internal/AsyncLocalSharpAuditScopeProvider.cs` — Immutable `ScopeNode` (`ISharpAuditScope Scope`, `ScopeNode? Parent`) stored in `AsyncLocal<ScopeNode?>`.
23. `src/SharpAudit.Core/Internal/SharpAuditScope.cs` — Implements `ISharpAuditScope` with per-scope `lock`, exception reference deduplication (`HashSet<Exception>`), and snapshot/freeze flag on save.
24. `src/SharpAudit.Core/AuditingManager.cs` — `Singleton` `IAuditingManager` implementing reuse-on-nested `BeginScope()`, `IAsyncDisposable` idempotent `SaveAsync`, contributor execution, `IAuditingPolicy.ShouldSaveSharpAudit`, and `ThrowOnSaveError` error isolation.
25. `src/SharpAudit.Core/AuditingPolicy.cs` — `Singleton` `IAuditingPolicy` implementing `ShouldAuditMethod`, `ShouldAuditEntity`, and the 5-step `ShouldSaveSharpAudit`.
26. `src/SharpAudit.Core/AuditSerializer.cs` — `Singleton` `IAuditSerializer` using `System.Text.Json` (`ReferenceHandler.IgnoreCycles`, `MaxDepth = 8`, `"{}"` fallback on depth/serialization errors), omitting `[DisableAuditing]` parameters/properties, redacting case-insensitive substring `SensitivePropertyNames` (including string-keyed dictionary keys) to `"***"`, skipping `IgnoredTypes` (with `null` conversion for polymorphic ignored types), returning raw truncated strings in `SerializeValue`, and truncating with `...[truncated]`.
27. `src/SharpAudit.Core/Stores/LoggerSharpAuditStore.cs` — `Singleton` default `ISharpAuditStore` writing structured JSON at `LogLevel.Information`.
28. `src/SharpAudit.Core/Providers/NullAuditUserProvider.cs` — `Singleton` default `IAuditUserProvider` returning empty `AuditUserInfo(null, null, null)`.
29. `src/SharpAudit.Core/Extensions/SharpAuditServiceCollectionExtensions.cs` — `AddAuditLogging(this IServiceCollection, Action<AuditingOptions>? = null)` registering all core services as `Singleton` via `TryAddSingleton`.
30. `tests/SharpAudit.Tests/SharpAudit.Tests.csproj` — Packages: `Microsoft.NET.Test.Sdk` (`17.11.1`), `xunit` (`2.9.2`), `xunit.runner.visualstudio` (`2.8.2`), `Microsoft.AspNetCore.Mvc.Testing` (`8.0.11`), `Microsoft.EntityFrameworkCore.Sqlite` (`8.0.11`).
31. `tests/SharpAudit.Tests/Fakes/InMemorySharpAuditStore.cs` — Thread-safe `ConcurrentQueue<SharpAuditInfo>` test double (`Logs`, `Clear()`).
32. `tests/SharpAudit.Tests/Core/AuditingManagerTests.cs` — Verifies: nested `BeginScope()` reuses outer scope and saves once; idempotent `SaveAsync()`; concurrent `Task.WhenAll` scopes do not bleed `AsyncLocal` state; concurrent appends inside one scope do not corrupt `SharpAuditInfo`; `IsEnabled = false` overrides `AlwaysLogOnException`; `ThrowOnSaveError = false` logs without throwing vs `ThrowOnSaveError = true` rethrows; `ISharpAuditContributor` enriches before `ShouldSaveSharpAudit`; exception deduplication by reference.
33. `tests/SharpAudit.Tests/Core/AuditingPolicyAndSerializerTests.cs` — Verifies: `[Audited]`/`[DisableAuditing]` method-vs-class precedence; `EntityHistorySelectors` empty (opt-out) vs populated (opt-in); `[DisableAuditing]` parameter/property omission; case-insensitive substring `SensitivePropertyNames` redaction (`NewPassword`, `ApiKey`, nested DTO properties) to `"***"`; circular reference handling; `IgnoredTypes` skipping; truncation with `...[truncated]`.

*   **Phase 1 Checkpoint:** `dotnet build SharpAudit.sln` (zero warnings in `src/*`) and `dotnet test SharpAudit.sln --filter "FullyQualifiedName~SharpAudit.Tests.Core"`.

---

### Phase 2: `SharpAudit.Interception` & Interception Tests

#### Files to Create / Modify

1. `SharpAudit.sln` (Modify) — Add `src/SharpAudit.Interception/SharpAudit.Interception.csproj`.
2. `src/SharpAudit.Interception/SharpAudit.Interception.csproj` — ProjectReference: `SharpAudit.Abstractions`; Package: `Castle.Core` (`5.1.1`).
3. `src/SharpAudit.Interception/AuditingInterceptor.cs` — `Singleton` `Castle.DynamicProxy.IInterceptor` supporting sync, `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>`; inspects `invocation.MethodInvocationTarget ?? invocation.Method` and `invocation.TargetType`; restores caller `AsyncLocal` synchronously after `invocation.Proceed()` on async local scopes; saves standalone sync local scopes via `SaveAsync(CancellationToken.None).GetAwaiter().GetResult()`; records exceptions into `scope.AddException(ex)` and rethrows.
4. `src/SharpAudit.Interception/Extensions/SharpAuditInterceptionServiceCollectionExtensions.cs` — Provides `AddAuditLoggingInterception()` (registering `ProxyGenerator` and `AuditingInterceptor` as `Singleton` via `TryAddSingleton`) plus `AddAuditedScoped/Transient/Singleton<TService, TImpl>()` and concrete-class `AddAuditedScoped/Transient/Singleton<TService>()` (resolving constructor args from `IServiceProvider` for `CreateClassProxy`).
5. `tests/SharpAudit.Tests/SharpAudit.Tests.csproj` (Modify) — Add ProjectReference to `SharpAudit.Interception`.
6. `tests/SharpAudit.Tests/Interception/AuditingInterceptorTests.cs` — Verifies: sync, `Task`, `Task<T>`, `ValueTask`, `ValueTask<T>` interception; standalone call without ambient scope creates & saves one `SharpAuditInfo` (CUJ 2); multiple calls inside explicit `BeginScope()` aggregate into one `SharpAuditInfo`; concurrent `Task.WhenAll` standalone async calls stay isolated; concrete-class `virtual` method interception with DI constructor injection; `[DisableAuditing]` on method/class/parameter; `AddAuditedSingleton` resolves cleanly with `ValidateScopes = true`.

*   **Phase 2 Checkpoint:** `dotnet build SharpAudit.sln` and `dotnet test SharpAudit.sln --filter "FullyQualifiedName~SharpAudit.Tests.Interception"`.

---

### Phase 3: `SharpAudit.EntityFrameworkCore` & EF Core SQLite Tests

#### Files to Create / Modify

1. `SharpAudit.sln` (Modify) — Add `src/SharpAudit.EntityFrameworkCore/SharpAudit.EntityFrameworkCore.csproj`.
2. `src/SharpAudit.EntityFrameworkCore/SharpAudit.EntityFrameworkCore.csproj` — ProjectReference: `SharpAudit.Abstractions`; Packages: `Microsoft.EntityFrameworkCore` (`8.0.11`), `Microsoft.EntityFrameworkCore.Relational` (`8.0.11`).
3. `src/SharpAudit.EntityFrameworkCore/Entities/SharpAuditRecord.cs`
4. `src/SharpAudit.EntityFrameworkCore/Entities/SharpAuditActionRecord.cs`
5. `src/SharpAudit.EntityFrameworkCore/Entities/EntityChangeRecord.cs`
6. `src/SharpAudit.EntityFrameworkCore/Entities/EntityPropertyChangeRecord.cs`
7. `src/SharpAudit.EntityFrameworkCore/EntityFrameworkCore/SharpAuditDbContext.cs` — Dedicated interceptor-free `DbContext` exposing the four `DbSet<T>` properties and calling `modelBuilder.ConfigureAuditLogging()`.
8. `src/SharpAudit.EntityFrameworkCore/EntityFrameworkCore/SharpAuditModelBuilderExtensions.cs` — `ConfigureAuditLogging(this ModelBuilder)` configuring tables, column max lengths, cascade-delete FKs, and indexes per the Relational Schema table.
9. `src/SharpAudit.EntityFrameworkCore/Interceptors/AuditingSaveChangesInterceptor.cs` — `Singleton` `SaveChangesInterceptor` using `ConditionalWeakTable<DbContext, List<PendingEntityChange>>`, overriding `SavingChanges`/`SavingChangesAsync`, `SavedChanges`/`SavedChangesAsync`, and `SaveChangesFailed`/`SaveChangesFailedAsync`; handles `Created`/`Updated`/`Deleted`, disconnected `Update()` equality check, temporary PK updates, composite PK formatting, `[DisableAuditing]` omission, `SensitivePropertyNames` redaction, and no-scope no-op.
10. `src/SharpAudit.EntityFrameworkCore/Stores/EfCoreSharpAuditStore.cs` — `Singleton` `ISharpAuditStore` using `IDbContextFactory<SharpAuditDbContext>` inside `TransactionScopeOption.Suppress` with `CancellationToken.None`.
11. `src/SharpAudit.EntityFrameworkCore/Extensions/SharpAuditEfCoreServiceCollectionExtensions.cs` — `AddAuditLoggingEntityFrameworkCore(this IServiceCollection, Action<DbContextOptionsBuilder>)` (registers `IDbContextFactory<SharpAuditDbContext>`, `AuditingSaveChangesInterceptor` as `Singleton`, and replaces `ISharpAuditStore` with `EfCoreSharpAuditStore` via `services.Replace(...)`) and `UseAuditLogging(this DbContextOptionsBuilder, IServiceProvider)`.
12. `tests/SharpAudit.Tests/SharpAudit.Tests.csproj` (Modify) — Add ProjectReference to `SharpAudit.EntityFrameworkCore`.
13. `tests/SharpAudit.Tests/EntityFrameworkCore/AuditingSaveChangesInterceptorTests.cs` — Uses SQLite `:memory:` with a shared open `SqliteConnection`; verifies `Created`/`Updated`/`Deleted` diffs, DB-generated `AUTOINCREMENT` key resolution (including `property.IsTemporary`), composite key formatting, disconnected `Update()` no-op property suppression, `SaveChangesFailedAsync` snapshot cleanup, `[DisableAuditing]` entity/property omission, `SensitivePropertyNames` redaction, and no-scope no-op.
14. `tests/SharpAudit.Tests/EntityFrameworkCore/EfCoreSharpAuditStoreTests.cs` — Uses SQLite `:memory:` with a shared open `SqliteConnection`; verifies full 4-table persistence and retrieval via `SharpAuditDbContext`, zero recursive entity changes when saving audit logs, and persistence of error audit logs when a business `DbContext` transaction rolls back.

*   **Phase 3 Checkpoint:** `dotnet build SharpAudit.sln` and `dotnet test SharpAudit.sln --filter "FullyQualifiedName~SharpAudit.Tests.EntityFrameworkCore"`.

---

### Phase 4: `SharpAudit.AspNetCore`, `SharpAudit.SampleApi`, `README.md`, & HTTP Integration Tests

#### Files to Create / Modify

1. `SharpAudit.sln` (Modify) — Add `src/SharpAudit.AspNetCore/SharpAudit.AspNetCore.csproj` and `samples/SharpAudit.SampleApi/SharpAudit.SampleApi.csproj`.
2. `src/SharpAudit.AspNetCore/SharpAudit.AspNetCore.csproj` — ProjectReference: `SharpAudit.Abstractions`; `FrameworkReference` `Microsoft.AspNetCore.App`.
3. `src/SharpAudit.AspNetCore/Providers/HttpContextAuditUserProvider.cs` — `Singleton` `IAuditUserProvider` reading `ClaimTypes.NameIdentifier`, `ClaimTypes.Name`, and `TenantIdClaimType` (`"tenant_id"`) from `IHttpContextAccessor`.
4. `src/SharpAudit.AspNetCore/Middleware/AuditLoggingMiddleware.cs` — Snapshots ordered `Endpoint.Metadata` before `_next(context)`, opens `BeginScope()`, captures HTTP metadata (with `IncludeQueryString` + redaction, `X-Correlation-Id`/`Activity.Current?.TraceId`/`TraceIdentifier`, `HttpContext.User` claims), inspects `IExceptionHandlerFeature`, normalizes `200 -> 500` on unhandled escaped exceptions before `Response.HasStarted`, and persists via `await handle.SaveAsync(CancellationToken.None)`.
5. `src/SharpAudit.AspNetCore/Extensions/SharpAuditAspNetCoreExtensions.cs` — `AddAuditLoggingAspNetCore(this IServiceCollection)` (calls `AddHttpContextAccessor()`, replaces `IAuditUserProvider`, adds ASP.NET Core `IgnoredTypes` via `IConfigureOptions<AuditingOptions>`) and `UseAuditLogging(this IApplicationBuilder)`.
6. `samples/SharpAudit.SampleApi/SharpAudit.SampleApi.csproj` — ProjectReferences to all 5 `src/*` libraries; Package: `Microsoft.EntityFrameworkCore.Sqlite` (`8.0.11`).
7. `samples/SharpAudit.SampleApi/Domain/Product.cs` — `Id` (`int`), `Name` (`string`), `Price` (`decimal`), `[DisableAuditing] InternalCost` (`decimal`), `ApiSecret` (`string?`).
8. `samples/SharpAudit.SampleApi/Data/SampleDbContext.cs` — Business `DbContext` with `DbSet<Product>`.
9. `samples/SharpAudit.SampleApi/Services/IProductService.cs` — `CreateProductRequest`, `UpdateProductRequest`, and `IProductService` (`GetAllAsync`, `CreateAsync`, `UpdateAsync`, `DeleteAsync`).
10. `samples/SharpAudit.SampleApi/Services/ProductService.cs` — `[Audited]` service mutating `SampleDbContext`.
11. `samples/SharpAudit.SampleApi/Controllers/ProductsController.cs` — `GET /products`, `POST /products`, `PUT /products/{id}`, `DELETE /products/{id}`, plus `[DisableAuditing] GET /audit-logs` returning stored `SharpAuditRecord`s via `IDbContextFactory<SharpAuditDbContext>`.
12. `samples/SharpAudit.SampleApi/Program.cs` — Configures SQLite (`Data Source=sample_audit.db` or configured connection string), wires `AddAuditLogging()`, `AddAuditLoggingAspNetCore()`, `AddAuditLoggingEntityFrameworkCore(...)`, `AddAuditedScoped<IProductService, ProductService>()`, `UseAuditLogging(sp)` on `SampleDbContext`, ensures both schemas are created (`EnsureCreated()` + `EnsureAuditTablesCreated` using `IRelationalDatabaseCreator.CreateTables()` when sharing a SQLite file), calls `UseAuditLogging()`, and declares `public partial class Program { }`.
13. `tests/SharpAudit.Tests/SharpAudit.Tests.csproj` (Modify) — Add ProjectReferences to `SharpAudit.AspNetCore` and `samples/SharpAudit.SampleApi`.
14. `tests/SharpAudit.Tests/AspNetCore/AuditLoggingMiddlewareTests.cs` — `TestServer` (`WebApplication` + `UseTestServer()`) integration tests verifying: `POST` with no proxied service or EF Core change is persisted (not dropped as empty); `GET` skipped when `IsEnabledForGetRequests = false` and recorded when `true` or endpoint has `[Audited]`; `[DisableAuditing]` endpoint skipped on success and recorded on unhandled exception when `AlwaysLogOnException = true`; unhandled exception normalizes `HttpStatusCode` to `500` and is not double-recorded with `AuditingInterceptor`; `IncludeQueryString = false` omits query string while `true` redacts sensitive query parameters; `HttpContext.User` claims and `X-Correlation-Id` are captured.
15. `tests/SharpAudit.Tests/SampleApi/SampleApiSmokeTests.cs` — `WebApplicationFactory<Program>` test using an isolated SQLite `:memory:` connection verifying `POST /products` creates a product, triggers intercepted service + EF Core change tracking, redacts `ApiSecret`, omits `InternalCost`, and `GET /audit-logs` returns the persisted record without auditing itself.
16. `README.md` — Package overview, quickstart DI/EF Core setup, configuration defaults, documented limitations (`ExecuteUpdate`/`ExecuteDelete`, explicit rollbacks, proxy blind spots), and build/test commands.

### Verification Plan

*   **Compilation/Build:** `dotnet build SharpAudit.sln` in `d:\SharpAudit` — zero errors and zero warnings across all five `src/*` projects (`TreatWarningsAsErrors = true`).
*   **Full Unit & Integration Test Suite:** `dotnet test SharpAudit.sln` — all tests in `SharpAudit.Tests` (`Core`, `Interception`, `EntityFrameworkCore`, `AspNetCore`, and `SampleApiSmokeTests`) pass on `net8.0`.

--------------------------------------------------------------------------------

*Drafted with EGM*
