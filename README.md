# SharpAudit

A modular **.NET 8 (LTS)** audit logging library (compatible with .NET 8, .NET 9, and .NET 10 runtimes) that groups ASP.NET Core HTTP request metadata, intercepted service method calls, and Entity Framework Core entity property diffs into a single aggregated `SharpAuditInfo` record per logical operation—built directly on standard .NET, ASP.NET Core, and Entity Framework Core with **minimal runtime dependencies**.

## Packages

| Project | Purpose |
| :--- | :--- |
| `SharpAudit.Abstractions` | Contracts (`IAuditingManager`, `ISharpAuditScope`, `ISharpAuditSaveHandle`, `IAuditingPolicy`, `IAuditSerializer`, `ISharpAuditStore`, `ISharpAuditContributor`, `IAuditUserProvider`), attributes (`[Audited]`, `[DisableAuditing]`), `AuditingOptions`, and DTO models. |
| `SharpAudit.Core` | `AuditingManager`, immutable `AsyncLocal` ambient scope provider, `AuditingPolicy`, `AuditSerializer` (JSON redaction including string-keyed dictionaries, cycle handling, depth fallback, truncation), `LoggerSharpAuditStore`, and `NullAuditUserProvider`. |
| `SharpAudit.Interception` | `Castle.Core` `DynamicProxy` `AuditingInterceptor` (sync, `Task`, `Task<T>`, `ValueTask`, `ValueTask<T>`) and DI helpers (`AddAuditLoggingInterception`, `AddAuditedScoped/Transient/Singleton` for interfaces and concrete classes). |
| `SharpAudit.EntityFrameworkCore` | `AuditingSaveChangesInterceptor`, dedicated interceptor-free `SharpAuditDbContext`, `ModelBuilder.ConfigureAuditLogging()`, and `EfCoreSharpAuditStore`. |
| `SharpAudit.AspNetCore` | `AuditLoggingMiddleware`, `HttpContextAuditUserProvider` (`TenantIdClaimType = "tenant_id"`), and ASP.NET Core `IgnoredTypes` registration (`IFormFile`, `IFormFileCollection`, `HttpContext`). |
| `samples/SharpAudit.SampleApi` | SQLite-backed ASP.NET Core Web API demonstrating HTTP, service interception, and EF Core auditing end-to-end, with a ready-to-import Postman collection (`SharpAudit.SampleApi.postman_collection.json`). |

## Quickstart

### 1. Register Services & Persistence

```csharp
builder.Services.AddAuditLogging(options =>
{
    options.ApplicationName = "MyApp";
    options.IsEnabledForGetRequests = false;
    options.AlwaysLogOnException = true;
});

builder.Services.AddAuditLoggingAspNetCore();

builder.Services.AddAuditLoggingEntityFrameworkCore(options =>
    options.UseSqlite(connectionString));

// Attach change-tracking interceptor to your business DbContext
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseSqlite(connectionString).UseAuditLogging(sp));

// Register audited services (interface proxy or concrete class proxy)
builder.Services.AddAuditedScoped<IProductService, ProductService>();
```

### 2. Wire ASP.NET Core Middleware

Place `UseAuditLogging()` after `UseRouting()` and `UseAuthentication()` (and inside `UseExceptionHandler()` if used):

```csharp
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAuditLogging();

app.MapControllers();
```

### 3. Opt-In / Opt-Out Attributes

- `[Audited]` — Explicitly enables auditing on a controller, endpoint, service class, method, or entity.
- `[DisableAuditing]` — Excludes a controller, endpoint, service class, method, parameter, entity, or property from auditing.

### 4. Explicit Non-HTTP Scopes

```csharp
await using var handle = auditingManager.BeginScope();
await productService.CreateAsync(request);
await handle.SaveAsync();
```

## Configuration Defaults (`AuditingOptions`)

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
| `IgnoredTypes` | `HashSet<Type>` | `CancellationToken`, `Stream`, `byte[]`, `Delegate` (+ `IFormFile`, `IFormFileCollection`, `HttpContext` with `AddAuditLoggingAspNetCore`) |
| `SensitivePropertyNames` | `HashSet<string>` (case-insensitive substring) | `"password"`, `"secret"`, `"token"`, `"apikey"`, `"authorization"`, `"privatekey"`, `"connectionstring"`, `"cookie"` |
| `EntityHistorySelectors` | `List<Func<Type, bool>>` | `[]` (empty = opt-out; non-empty = opt-in) |

## Known Limitations

- **EF Core bulk operations (`ExecuteUpdate` / `ExecuteDelete`):** EF Core 8 bulk APIs bypass `ChangeTracker` and `SaveChangesInterceptor`, so no `EntityChangeInfo` is generated. Service method interception still captures the invoking method and arguments.
- **Explicit transaction rollback after `SaveChangesAsync`:** `AuditingSaveChangesInterceptor` captures changes when `SaveChanges` / `SaveChangesAsync` completes rather than on two-phase transaction commit. If application code opens an explicit `BeginTransactionAsync()`, calls `SaveChangesAsync()`, and later calls `RollbackAsync()`, `EntityChangeInfo` entries from that save will already be in the ambient scope; callers can clear or annotate `IAuditingManager.Current.Log` on rollback.
- **`Castle.Core` proxy blind spots:** Non-`virtual` methods on concrete classes, `sealed` classes, and internal `this.OtherMethod()` self-calls bypass `DynamicProxy` interception silently. Prefer interface registrations (`AddAuditedScoped<IService, Impl>()`) where possible.

## Build, Test & Run

```powershell
# Build all libraries, sample API, and tests (TreatWarningsAsErrors=true in src/*)
dotnet build SharpAudit.sln

# Run the full unit and integration test suite
dotnet test SharpAudit.sln

# Run the sample API locally
dotnet run --project samples/SharpAudit.SampleApi --urls http://localhost:5099
```

### Trying the Sample API with Postman

1. Start the sample API (`http://localhost:5099`).
2. Import `samples/SharpAudit.SampleApi/SharpAudit.SampleApi.postman_collection.json` into Postman.
3. Run the collection (`POST /products` → `GET /products` → `PUT /products/{{productId}}` → `DELETE /products/{{productId}}` → `GET /audit-logs`) to verify captured actions, entity property diffs, secret redaction (`"***"`), `[DisableAuditing]` exclusions, and non-self-auditing `/audit-logs`.
