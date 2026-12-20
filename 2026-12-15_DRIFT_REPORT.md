## docs/designs/audit-log-framework.md

- **Document status not updated**: Line 4 still marks the design as `Status: Proposed` even though all four phases are implemented.
- **Internal spec / signature mismatch for `IAuditingPolicy.ShouldSaveSharpAudit`**: Architecture prose (lines 118 and 136) describes `ShouldSaveSharpAudit(ISharpAuditScope scope, AuditingOptions options)`, whereas the Contracts block (line 273) and implemented `src/SharpAudit.Abstractions/Contracts/IAuditingPolicy.cs` / `src/SharpAudit.Core/AuditingPolicy.cs` use the single-parameter `ShouldSaveSharpAudit(ISharpAuditScope scope)` (reading injected `IOptions<AuditingOptions>`).
- **Broader `ThrowOnSaveError` catch scope in `AuditingManager`**: The design (line 143) specifies catching/logging errors from `ISharpAuditStore.SaveAsync`. `src/SharpAudit.Core/AuditingManager.cs` wraps `ISharpAuditContributor.ContributeAsync` and `IAuditingPolicy.ShouldSaveSharpAudit` in the same `try/catch`, swallowing contributor and policy exceptions when `ThrowOnSaveError == false`.
- **Undocumented serializer behaviors in `AuditSerializer`**: `src/SharpAudit.Core/AuditSerializer.cs` adds `SensitiveStringDictionaryConverterFactory` (redacting dictionary keys), `IgnoredTypeJsonConverterFactory` (writing `null` for polymorphic ignored types), raw non-JSON-quoted string passthrough in `SerializeValue`, and silent `"{}"` fallback on `JsonException` / `NotSupportedException` (e.g., when `MaxDepth = 8` is exceeded), none of which are described in the design doc.
- **Undocumented public API members**:
  - `SharpAuditInterceptionServiceCollectionExtensions.AddAuditLoggingInterception(this IServiceCollection)` in `src/SharpAudit.Interception/Extensions/SharpAuditInterceptionServiceCollectionExtensions.cs`.
  - `HttpContextAuditUserProvider.TenantIdClaimType` public constant in `src/SharpAudit.AspNetCore/Providers/HttpContextAuditUserProvider.cs`.
- **Sensitive property redaction on `Created`/`Deleted` vs. prose**: The design (line 165) states sensitive properties have *both* `OriginalValue` and `NewValue` replaced with `"***"`. `src/SharpAudit.EntityFrameworkCore/Interceptors/AuditingSaveChangesInterceptor.cs` sets `OriginalValue = null, NewValue = "***"` on `Created` and `OriginalValue = "***", NewValue = null` on `Deleted` (replacing both only on `Updated`).
- **Undocumented filtering in `AuditingSaveChangesInterceptor`**: `src/SharpAudit.EntityFrameworkCore/Interceptors/AuditingSaveChangesInterceptor.cs` adds `IsAuditRecordEntity(...)` to exclude `SharpAudit*Record` entity types and omits `Updated` `EntityChangeInfo` entries when `PropertyChanges.Count == 0`.
- **Middleware integration test harness divergence**: Phase 4 item 14 (line 432) specifies `WebApplicationFactory` for `tests/SharpAudit.Tests/AspNetCore/AuditLoggingMiddlewareTests.cs`, whereas the implementation uses `WebApplication.CreateBuilder()` with `builder.WebHost.UseTestServer()` directly.
- **SampleApi implementation details not reflected in the design**:
  - `samples/SharpAudit.SampleApi/Services/IProductService.cs` defines `CreateProductRequest` and `UpdateProductRequest` DTOs not listed in the design.
  - `samples/SharpAudit.SampleApi/Controllers/ProductsController.cs` injects `IDbContextFactory<SharpAuditDbContext>` instead of `SharpAuditDbContext` directly.
  - `samples/SharpAudit.SampleApi/Program.cs` uses a custom `EnsureAuditTablesCreated` helper (`sqlite_master` query + `IRelationalDatabaseCreator.CreateTables()`) in addition to `EnsureCreated()` to create both schemas in the same SQLite database.
- **Unreferenced repository artifacts**: `samples/SharpAudit.SampleApi/SharpAudit.SampleApi.postman_collection.json`, runtime `samples/SharpAudit.SampleApi/sample_audit.db*` files, and root `design_draft.md` exist in the workspace without being referenced in `docs/designs/audit-log-framework.md`.

## README.md

- **Missing contract in Packages table**: `SharpAudit.Abstractions` lists 7 contracts but omits `ISharpAuditSaveHandle`.
- **Undocumented public helper & Postman artifact**: `AddAuditLoggingInterception()` and `samples/SharpAudit.SampleApi/SharpAudit.SampleApi.postman_collection.json` are not mentioned in `README.md`.
