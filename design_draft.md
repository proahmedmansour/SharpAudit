# SharpAudit Framework

*   **Author:** Ahmed Mohammed Taha
*   **Status:** Draft
*   **Date:** 2026-12-15

--------------------------------------------------------------------------------

## Overview

`SharpAudit` is a modular .NET 8 / .NET 9 audit logging library for recording who did what, when, and what data changed inside a .NET application. It captures one aggregated audit record per logical operation—combining HTTP request metadata, intercepted service method calls, and Entity Framework Core entity property diffs—using standard .NET, ASP.NET Core, and Entity Framework Core primitives.

## The Problem

Standard .NET logging (`ILogger`, Serilog, OpenTelemetry) records unstructured or flat log lines per event. When a single business request hits an ASP.NET Core endpoint, invokes application services, and updates multiple database entities, correlating the HTTP caller, the method arguments, and the exact before/after field values requires manual plumbing in every application.

Teams that want cohesive, structured auditing today either:
1. Adopt heavy, opinionated application frameworks with invasive startup, module, and DI requirements, which is impractical for existing or standalone ASP.NET Core applications.
2. Re-implement ad-hoc `SaveChanges` overrides and middleware in each project, often missing ambient scope correlation, exception-only logging, or method-level opt-in/opt-out rules.

This library provides a standalone set of NuGet-ready .NET packages built directly on `Microsoft.Extensions.*`, ASP.NET Core, and Entity Framework Core.

## Goals

*   **Single Aggregated Record per Scope:** Group HTTP request details, service method calls, and EF Core entity changes under one `SharpAuditInfo` record per ambient `AsyncLocal` scope.
*   **Three Capture Channels:** Support ASP.NET Core HTTP request/endpoint auditing, EF Core entity change tracking (`Added`, `Modified`, `Deleted` with property old/new values), and non-HTTP application service method interception (`[Audited]`, `[DisableAuditing]`).
*   **Minimal Runtime Dependencies:** Depend only on .NET 8 / .NET 9 BCL, `Microsoft.Extensions.*`, ASP.NET Core, and Entity Framework Core (plus a lightweight proxy library if needed for interception).
*   **Configurable Policies:** Allow applications to configure global enable/disable, `IsEnabledForGetRequests`, `AlwaysLogOnException`, entity-type selectors, and ignored property/type filters.
*   **Extensible Storage & Enrichment:** Expose `ISharpAuditStore` for persistence (with a built-in EF Core store and a fallback logger/in-memory store) and `ISharpAuditContributor` for enriching records before saving.
*   **Verified End-to-End:** Deliver a compiling solution with unit tests, SQLite/InMemory EF Core tests, `WebApplicationFactory` HTTP tests, and a runnable sample Web API.

## Non-Goals

*   **No External Message Brokers or Third-Party Sinks:** Kafka, RabbitMQ, Serilog, and OpenTelemetry sinks are out of scope for the initial build; `ISharpAuditStore` provides the extension point for adding them later.
*   **No UI Dashboard or Query API:** Administrative UIs, retention cleanup jobs, and reporting endpoints are out of scope.
*   **No `.NET Standard 2.0` Multi-Targeting:** Target .NET 8 and .NET 9 only.
*   **No Docker / External DB Test Containers:** Automated verification uses EF Core InMemory and SQLite.

## Open Questions

None. (The service interception mechanism was resolved in favor of `Castle.Core` `DynamicProxy`.)

## Critical User Journeys (CUJs)

### CUJ 1: Auditing an HTTP Request That Mutates Entities

*   **Given**: An ASP.NET Core application configured with `AddAuditLogging()`, `UseAuditLogging()`, and an EF Core `DbContext` using the audit `SaveChangesInterceptor`.
*   **When**: A client sends a `POST` request to an endpoint that creates or updates a tracked entity and returns `200 OK` (or throws an unhandled exception).
*   **Then**: One `SharpAuditInfo` record is persisted via `ISharpAuditStore` containing the HTTP method, URL, status code, duration, user/client metadata, any exceptions, and the `EntityChangeInfo` entries with old and new property values.

### CUJ 2: Auditing Non-HTTP Service Calls (Background Jobs or Direct Calls)

*   **Given**: A service registered with audit interception and decorated with `[Audited]` (or a method decorated with `[Audited]`), invoked outside an HTTP request (for example, in a worker or unit test).
*   **When**: The caller invokes the service method inside or outside an explicit `IAuditingManager.BeginScope()`.
*   **Then**: If no ambient HTTP scope exists, the interceptor (or explicit scope) records an `SharpAuditInfo` containing an `SharpAuditActionInfo` with the service name, method name, serialized parameters, execution duration, and any exception.

### CUJ 3: Opting Out Sensitive Endpoints, Types, or Properties

*   **Given**: An endpoint, service, or entity decorated with `[DisableAuditing]` or excluded via `AuditingOptions` (such as `GET` requests when `IsEnabledForGetRequests = false`, or password/token properties).
*   **When**: The request executes or the entity is saved.
*   **Then**: Excluded endpoints/methods are not recorded (unless `AlwaysLogOnException` triggers on an unhandled exception), and excluded entity types or properties are omitted from `EntityChangeInfo` and `SharpAuditActionInfo`.

## Technical Plan (Architecture)

### 1. Package and Project Structure

The solution is split into five library projects with unidirectional dependencies so applications only reference the channels they use:

```text
SharpAudit.Abstractions
   ▲
   ├── SharpAudit.Core (depends on Abstractions)
   │      ▲
   │      ├── SharpAudit.AspNetCore (depends on Core)
   │      ├── SharpAudit.EntityFrameworkCore (depends on Core)
   │      └── SharpAudit.Interception (depends on Core + Castle.Core)
```

*   `SharpAudit.Abstractions`: Contracts, attributes (`[Audited]`, `[DisableAuditing]`), options (`AuditingOptions`), and DTOs (`SharpAuditInfo`, `SharpAuditActionInfo`, `EntityChangeInfo`, `EntityPropertyChangeInfo`). Zero external dependencies beyond `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Options`.
*   `SharpAudit.Core`: `AuditingManager`, `AsyncLocal` ambient scope provider, `AuditingHelper` (policy evaluation and parameter serialization/redaction), `ISharpAuditContributor` pipeline, and `LoggerSharpAuditStore` / `InMemorySharpAuditStore`.
*   `SharpAudit.AspNetCore`: `AuditLoggingMiddleware`, `HttpContext` user/client/correlation extractors, and endpoint metadata inspection.
*   `SharpAudit.EntityFrameworkCore`: `AuditingSaveChangesInterceptor` for entity change capture, `ISharpAuditDbContext` / `ModelBuilder.ConfigureAuditLogging()` mappings, and `EfCoreSharpAuditStore`.
*   `SharpAudit.Interception`: `Castle.Core` `ProxyGenerator` integration, `AuditingInterceptor` (sync, `Task`, `Task<T>`), and `IServiceCollection` registration extensions (`AddAuditedScoped`, `AddAuditedTransient`, `AddAuditedSingleton`, plus assembly/type-predicate scanning).

### 2. Request and Scope Data Flow

```text
HTTP Request / Direct Call
        │
        ▼
[AuditLoggingMiddleware] (or explicit IAuditingManager.BeginScope)
        │  Creates SharpAuditScope (AsyncLocal) with SharpAuditInfo
        ▼
[AuditingInterceptor (Castle.Core)]
        │  Appends SharpAuditActionInfo (service, method, redacted params, duration)
        ▼
[DbContext.SaveChanges / SaveChangesAsync]
        │  AuditingSaveChangesInterceptor:
        │   1. SavingChanges: snapshots Added/Modified/Deleted entries & old/new values
        │   2. SavedChanges: resolves DB-generated EntityId & appends EntityChangeInfo
        ▼
[Scope Disposal / SaveAsync]
        │  1. Evaluates save rules (IsEnabled, GetRequests, AlwaysLogOnException, Empty-log check)
        │  2. Runs ISharpAuditContributor.PostContributeAsync(...)
        │  3. Persists SharpAuditInfo via ISharpAuditStore.SaveAsync(...)
```

### 3. Core Data Model (`SharpAudit.Abstractions`)

*   `SharpAuditInfo`: Top-level record holding `Id` (`Guid`), `ApplicationName`, `UserId`, `UserName`, `TenantId`, `ImpersonatorUserId`, `ExecutionTime`, `ExecutionDuration` (ms), `ClientIpAddress`, `ClientName`, `BrowserInfo`, `HttpMethod`, `Url`, `HttpStatusCode`, `CorrelationId`, `Comments`, `Exceptions` (`List<string>`), `Actions` (`List<SharpAuditActionInfo>`), `EntityChanges` (`List<EntityChangeInfo>`), and `ExtraProperties` (`Dictionary<string, object?>`).
*   `SharpAuditActionInfo`: `ServiceName`, `MethodName`, `Parameters` (JSON string), `ExecutionTime`, `ExecutionDuration` (ms), and `ExtraProperties`.
*   `EntityChangeInfo`: `ChangeTime`, `ChangeType` (`Created`, `Updated`, `Deleted`), `EntityId` (string), `EntityTypeFullName`, `PropertyChanges` (`List<EntityPropertyChangeInfo>`), and `ExtraProperties`.
*   `EntityPropertyChangeInfo`: `PropertyName`, `PropertyTypeFullName`, `OriginalValue` (JSON/string), and `NewValue` (JSON/string).

### 4. Scope Lifecycle and Save Policy (`SharpAudit.Core`)

*   `IAuditingManager.BeginScope()` pushes a new `ISharpAuditScope` onto an `AsyncLocal` stack and restores the previous scope on disposal. Nested scopes reuse or isolate safely without leaking across `async` boundaries.
*   When the outermost `SharpAuditSaveHandle` is disposed (or `SaveAsync()` is called):
    1. `ISharpAuditContributor.PreContributeAsync` / `PostContributeAsync` enrich `SharpAuditInfo`.
    2. `AuditingHelper.ShouldSaveSharpAudit(SharpAuditInfo, AuditingOptions)` decides whether to persist:
       *   Always save if `Exceptions.Count > 0` and `AlwaysLogOnException == true`.
       *   Skip if `IsEnabled == false`.
       *   For HTTP `GET` requests, skip if `IsEnabledForGetRequests == false` and there are no entity changes or explicit `[Audited]` overrides.
       *   Skip empty logs (no actions, no entity changes, and no exceptions) unless `SaveEmptyLogs == true`.
    3. `ISharpAuditStore.SaveAsync(SharpAuditInfo)` persists the record. Errors in `SaveAsync` are caught and logged to `ILogger` by default so auditing failures do not break business requests (configurable via `ThrowOnSaveError`).

### 5. ASP.NET Core Integration (`SharpAudit.AspNetCore`)

*   `AuditLoggingMiddleware` runs early in the pipeline (after routing/authentication so `Endpoint` metadata and `ClaimsPrincipal` are populated).
*   Reads `Endpoint.Metadata` for `[Audited]` and `[DisableAuditing]` on the controller/action/endpoint.
*   Captures `HttpMethod`, `Path + QueryString` (with optional query-string redaction), `RemoteIpAddress`, `User-Agent`, `TraceIdentifier` / `X-Correlation-Id`, and `Response.StatusCode`.
*   Wraps `await _next(context)` in a `try/catch/finally` block: records unhandled exceptions in `SharpAuditInfo.Exceptions` and rethrows so exception-handling middleware still formats the HTTP response.
*   `IAuditUserProvider` extracts `UserId`, `UserName`, and `TenantId` from `HttpContext.User` claims (`ClaimTypes.NameIdentifier`, `ClaimTypes.Name`, `"tenant_id"`), overridable by applications.

### 6. EF Core Change Tracking & Persistence (`SharpAudit.EntityFrameworkCore`)

*   **Change Capture (`AuditingSaveChangesInterceptor`):**
    *   In `SavingChanges` / `SavingChangesAsync`: iterates `DbContext.ChangeTracker.Entries()`, filters out audit-log entities themselves (to prevent infinite recursion) and `[DisableAuditing]` entity types, and records `Added`, `Modified`, and `Deleted` entries. For `Modified` entities, only properties with `IsModified == true` (excluding `[DisableAuditing]` properties and sensitive property names) are recorded.
    *   Holds pending `(EntityEntry, EntityChangeInfo)` pairs in `AsyncLocal` / per-context state until `SavedChanges` / `SavedChangesAsync`, where database-generated primary keys (e.g., `IDENTITY` / `AUTOINCREMENT`) are read from `entry.Properties` and written to `EntityChangeInfo.EntityId`.
    *   If `SaveChanges` fails, `SaveChangesFailed` / `SaveChangesFailedAsync` clears the pending snapshot without emitting false entity changes.
*   **EF Core Store (`EfCoreSharpAuditStore`):**
    *   Maps `SharpAuditRecord`, `SharpAuditActionRecord`, `EntityChangeRecord`, and `EntityPropertyChangeRecord` into any EF Core `DbContext` via `modelBuilder.ConfigureAuditLogging()`.
    *   Uses a separate `IServiceScope` or `IDbContextFactory` (or dedicated `SharpAuditDbContext`) when saving so an aborted business transaction does not roll back the audit record for a failed request.

### 7. Service Method Interception (`SharpAudit.Interception`)

*   Uses `Castle.DynamicProxy.ProxyGenerator` to wrap registered services.
*   `AuditingInterceptor` intercepts synchronous methods, `Task`, and `Task<T>` without blocking on `.Result` (async continuations measure accurate wall-clock duration and capture async exceptions).
*   Evaluates auditing eligibility via `IAuditingHelper.ShouldAuditMethod(methodInfo, type)`:
    *   `[DisableAuditing]` on method or class disables interception.
    *   `[Audited]` on method or class enables interception.
    *   When neither attribute is present, follows `AuditingOptions.DefaultAuditServiceMethods` (default `true` for registered proxied services).
*   Serializes method arguments as a JSON object keyed by parameter name, skipping `CancellationToken`, `Stream`, `IFormFile`, `AuditingOptions.IgnoredTypes`, and parameters/properties marked `[DisableAuditing]` or matching sensitive names.

## Alternatives Considered

### Alternative A: `System.Reflection.DispatchProxy` for Service Interception

*   **Pros**: Built into the .NET BCL with zero external NuGet dependencies; simpler trimming/AOT story.
*   **Cons**: Can only wrap services registered by interface; concrete class registrations without interfaces cannot be intercepted.
*   **Reason for Rejection**: Rejected by author: `Castle.Core` `DynamicProxy` was selected so both interface-based services and `virtual` methods on concrete classes can be intercepted.

### Alternative B: Inherited `AuditingDbContext` Base Class Instead of `SaveChangesInterceptor`

*   **Pros**: Direct override of `SaveChanges` / `SaveChangesAsync` without configuring `AddInterceptors(...)` on `DbContextOptionsBuilder`.
*   **Cons**: Forces consuming applications to change their `DbContext` base class, which conflicts with `IdentityDbContext` or existing custom base `DbContext` classes.
*   **Reason for Rejection**: Rejected by author: `SaveChangesInterceptor` works with any existing `DbContext` without inheritance changes.

### Alternative C: `ILogger`-Only Output Without a Built-In EF Core Store

*   **Pros**: Eliminates EF Core entity mappings, `SharpAuditRecord` tables, and separate-scope persistence handling.
*   **Cons**: Forces every consuming application to build its own structured storage and property-diff tables.
*   **Reason for Rejection**: Rejected by author: Shipping `EfCoreSharpAuditStore` behind `ISharpAuditStore` gives applications a working relational store while keeping `ISharpAuditStore` swappable.

--------------------------------------------------------------------------------

## Non-Functional Requirements

*   **Security & Privacy**: Method parameters and entity property changes must omit or redact properties marked `[DisableAuditing]` and property names matching `AuditingOptions.SensitivePropertyNames` (defaulting to `Password`, `PasswordHash`, `Secret`, `Token`, `AccessToken`, `RefreshToken`, `ApiKey`). Audit store entities themselves are excluded from `AuditingSaveChangesInterceptor` to prevent recursive logging.
*   **Performance & Reliability**: `AuditingInterceptor` must handle `Task` and `Task<T>` via async continuations without synchronous `.Wait()` or `.Result` blocking. Persistence failures in `ISharpAuditStore.SaveAsync` are caught and logged via `ILogger` by default (`ThrowOnSaveError = false`) so auditing errors do not break business requests.

## Detailed Implementation Plan

### Target Files to Create

#### 1. `SharpAudit.sln`, `Directory.Build.props`, `README.md` (Create)
*   **Type / Scope**: Solution, MSBuild configuration, and repository documentation.
*   **Proposed Changes**:
    *   `Directory.Build.props`: Configure `TargetFrameworks` (`net8.0;net9.0`), `Nullable` (`enable`), `ImplicitUsings` (`enable`), and `TreatWarningsAsErrors` (`false` for samples/tests, `true` or clean build for `src/*`).
    *   `SharpAudit.sln`: Register all five `src/*` libraries, `samples/SharpAudit.SampleApi`, and `tests/SharpAudit.Tests`.
    *   `README.md`: Document package responsibilities, DI registration, EF Core setup, and verification commands.

#### 2. `src/SharpAudit.Abstractions/SharpAudit.Abstractions.csproj` and Contracts/Models (Create)
*   **Type / Scope**: Core abstractions library (`Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Options`).
*   **Proposed Changes**:
    *   `Attributes/AuditedAttribute.cs` and `Attributes/DisableAuditingAttribute.cs`: Attribute classes targeting `Class | Method | Property`.
    *   `Models/EntityChangeType.cs`: Enum `{ Created = 0, Updated = 1, Deleted = 2 }`.
    *   `Models/EntityPropertyChangeInfo.cs`: `PropertyName`, `PropertyTypeFullName`, `OriginalValue`, `NewValue`.
    *   `Models/EntityChangeInfo.cs`: `ChangeTime`, `ChangeType`, `EntityId`, `EntityTypeFullName`, `PropertyChanges`, `ExtraProperties`.
    *   `Models/SharpAuditActionInfo.cs`: `ServiceName`, `MethodName`, `Parameters`, `ExecutionTime`, `ExecutionDuration`, `ExtraProperties`.
    *   `Models/SharpAuditInfo.cs`: Full audit record DTO with `Id`, user/tenant fields, HTTP fields, `Exceptions`, `Actions`, `EntityChanges`, `Comments`, and `ExtraProperties`.
    *   `Options/AuditingOptions.cs`: `IsEnabled`, `ApplicationName`, `IsEnabledForGetRequests`, `AlwaysLogOnException`, `SaveEmptyLogs`, `ThrowOnSaveError`, `DefaultAuditServiceMethods`, `IgnoredTypes`, `SensitivePropertyNames`, `EntityHistorySelectors`.
    *   `Contracts/ISharpAuditScope.cs`, `ISharpAuditSaveHandle.cs`, `IAuditingManager.cs`, `IAuditingHelper.cs`, `ISharpAuditStore.cs`, `ISharpAuditContributor.cs`, `IAuditUserProvider.cs` (with `AuditUserInfo`).

#### 3. `src/SharpAudit.Core/SharpAudit.Core.csproj` and Core Runtime (Create)
*   **Type / Scope**: Core runtime library (`Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options`, `System.Text.Json`).
*   **Proposed Changes**:
    *   `Internal/AsyncLocalSharpAuditScopeProvider.cs`: Thread-safe `AsyncLocal` scope stack returning `IDisposable` handles that restore the prior scope on disposal.
    *   `AuditingManager.cs`: Implements `IAuditingManager.BeginScope()`, creates `SharpAuditInfo`, runs `ISharpAuditContributor` hooks, evaluates `ShouldSaveSharpAudit`, and invokes `ISharpAuditStore.SaveAsync`.
    *   `AuditingHelper.cs`: Implements `ShouldAuditMethod`, `ShouldAuditEntity`, `ShouldSaveSharpAudit`, and `SerializeParameters` (redacting `[DisableAuditing]` and `SensitivePropertyNames`, skipping `IgnoredTypes`).
    *   `Stores/LoggerSharpAuditStore.cs` and `Stores/InMemorySharpAuditStore.cs`: Default `ILogger`-based store and thread-safe `ConcurrentQueue<SharpAuditInfo>` store for testing.
    *   `Providers/NullAuditUserProvider.cs`: Default no-op `IAuditUserProvider`.
    *   `Extensions/SharpAuditServiceCollectionExtensions.cs`: `AddAuditLogging(Action<AuditingOptions>?)` registering core services via `TryAdd*`.

#### 4. `src/SharpAudit.AspNetCore/SharpAudit.AspNetCore.csproj` and HTTP Middleware (Create)
*   **Type / Scope**: ASP.NET Core integration (`FrameworkReference` `Microsoft.AspNetCore.App`).
*   **Proposed Changes**:
    *   `Providers/HttpContextAuditUserProvider.cs`: Extracts `UserId`, `UserName`, and `TenantId` from `IHttpContextAccessor.HttpContext?.User`.
    *   `Middleware/AuditLoggingMiddleware.cs`: Opens `IAuditingManager.BeginScope()`, populates HTTP method, URL, IP, User-Agent, correlation ID, and status code, checks `Endpoint.Metadata` for `[Audited]`/`[DisableAuditing]`, captures exceptions without swallowing them, and calls `SaveAsync()` in `finally`.
    *   `Extensions/SharpAuditAspNetCoreExtensions.cs`: `AddAuditLoggingAspNetCore()` and `UseAuditLogging()`.

#### 5. `src/SharpAudit.EntityFrameworkCore/SharpAudit.EntityFrameworkCore.csproj` and EF Core Integration (Create)
*   **Type / Scope**: EF Core change tracking and relational persistence (`Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Relational`).
*   **Proposed Changes**:
    *   `Entities/SharpAuditRecord.cs`, `SharpAuditActionRecord.cs`, `EntityChangeRecord.cs`, `EntityPropertyChangeRecord.cs`: Relational entity classes with navigation properties and JSON-serialized `Parameters` / `ExtraProperties`.
    *   `EntityFrameworkCore/ISharpAuditDbContext.cs` and `SharpAuditDbContext.cs`: Default `DbContext` exposing the four `DbSet<T>` properties.
    *   `EntityFrameworkCore/SharpAuditModelBuilderExtensions.cs`: `ConfigureAuditLogging(this ModelBuilder)` configuring table names, indexes (`ExecutionTime`, `UserId`, `CorrelationId`), and string column lengths.
    *   `Interceptors/AuditingSaveChangesInterceptor.cs`: `SaveChangesInterceptor` capturing `Added`/`Modified`/`Deleted` changes in `SavingChanges`/`SavingChangesAsync` and finalizing generated keys in `SavedChanges`/`SavedChangesAsync` (skipping audit-log entity types).
    *   `Stores/EfCoreSharpAuditStore.cs`: Persists `SharpAuditInfo` into `TDbContext` inside a fresh `IServiceScope` so failed business transactions do not roll back error audit logs.
    *   `Extensions/SharpAuditEfCoreServiceCollectionExtensions.cs`: `AddAuditLoggingEntityFrameworkCore<TDbContext>()` registering the interceptor and `EfCoreSharpAuditStore`.

#### 6. `src/SharpAudit.Interception/SharpAudit.Interception.csproj` and Proxy Interception (Create)
*   **Type / Scope**: Service method interception (`Castle.Core`).
*   **Proposed Changes**:
    *   `AuditingInterceptor.cs`: `Castle.DynamicProxy.IInterceptor` supporting synchronous methods, `Task`, and `Task<T>` via continuation wrappers; records `SharpAuditActionInfo` into the active `ISharpAuditScope` or creates a local scope if none exists.
    *   `Extensions/SharpAuditInterceptionServiceCollectionExtensions.cs`: `AddAuditedScoped<TService, TImpl>()`, `AddAuditedTransient<TService, TImpl>()`, `AddAuditedSingleton<TService, TImpl>()`, plus concrete-class `AddAuditedScoped<TService>()` overloads.

#### 7. `samples/SharpAudit.SampleApi/*` (Create)
*   **Type / Scope**: Runnable ASP.NET Core Web API sample using SQLite.
*   **Proposed Changes**:
    *   `SharpAudit.SampleApi.csproj`, `Domain/Product.cs`, `Data/SampleDbContext.cs` (implementing `ISharpAuditDbContext`), `Services/IProductService.cs`, `Services/ProductService.cs`, `Controllers/ProductsController.cs`, and `Program.cs` wiring all three capture channels plus a `GET /audit-logs` inspection endpoint.

#### 8. `tests/SharpAudit.Tests/*` (Create)
*   **Type / Scope**: xUnit unit and integration test suite (`xunit`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.InMemory`).
*   **Proposed Changes**:
    *   `Core/AuditingManagerTests.cs`: Nested `AsyncLocal` scopes, `AlwaysLogOnException`, `SaveEmptyLogs`, and `ISharpAuditContributor` execution order.
    *   `Core/AuditingHelperTests.cs`: `[Audited]`/`[DisableAuditing]` precedence, `SensitivePropertyNames` redaction, and `IgnoredTypes` filtering.
    *   `Interception/AuditingInterceptorTests.cs`: Sync, `Task`, `Task<T>`, exception capture, and concrete-class `virtual` method interception.
    *   `EntityFrameworkCore/AuditingSaveChangesInterceptorTests.cs`: `Created`/`Updated`/`Deleted` property diffs, DB-generated key resolution, and `[DisableAuditing]` entity/property exclusion.
    *   `EntityFrameworkCore/EfCoreSharpAuditStoreTests.cs`: Persistence and retrieval of `SharpAuditRecord` graphs in SQLite.
    *   `AspNetCore/AuditLoggingMiddlewareTests.cs`: End-to-end `WebApplicationFactory` tests for `POST`, `GET` (`IsEnabledForGetRequests` on/off), `[DisableAuditing]` endpoint, and unhandled exception logging.

### Verification Plan

*   **Compilation/Build**: Run `dotnet build SharpAudit.sln` in `d:\SharpAudit` and verify zero errors across `net8.0` / `net9.0` targets.
*   **Unit & Integration Tests**: Run `dotnet test SharpAudit.sln` and verify all tests in `SharpAudit.Tests` pass (covering Core, Interception, EF Core SQLite/InMemory, and AspNetCore `WebApplicationFactory`).
*   **Sample Smoke Check**: Build `samples/SharpAudit.SampleApi` as part of `dotnet build SharpAudit.sln` and verify startup wiring via `WebApplicationFactory` or `dotnet run`.

--------------------------------------------------------------------------------

*Drafted with EGM*
