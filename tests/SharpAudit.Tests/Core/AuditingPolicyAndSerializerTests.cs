using System.Text.Json;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Options;
using SharpAudit.Core;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharpAudit.Tests.Core;

public sealed class AuditingPolicyAndSerializerTests
{
    [Fact]
    public void ShouldAuditMethod_Method_Attribute_Overrides_Class_Attribute()
    {
        var policy = new AuditingPolicy(Options.Create(new AuditingOptions { DefaultAuditServiceMethods = true }));

        var disabledClassDefaultMethod = typeof(DisabledService).GetMethod(nameof(DisabledService.DefaultMethod))!;
        var disabledClassForcedMethod = typeof(DisabledService).GetMethod(nameof(DisabledService.ForcedMethod))!;
        var auditedClassDisabledMethod = typeof(AuditedService).GetMethod(nameof(AuditedService.DisabledMethod))!;
        var auditedClassDefaultMethod = typeof(AuditedService).GetMethod(nameof(AuditedService.DefaultMethod))!;

        Assert.False(policy.ShouldAuditMethod(disabledClassDefaultMethod, typeof(DisabledService)));
        Assert.True(policy.ShouldAuditMethod(disabledClassForcedMethod, typeof(DisabledService)));
        Assert.False(policy.ShouldAuditMethod(auditedClassDisabledMethod, typeof(AuditedService)));
        Assert.True(policy.ShouldAuditMethod(auditedClassDefaultMethod, typeof(AuditedService)));
    }

    [Fact]
    public void ShouldAuditMethod_Implementation_Overrides_Interface_And_Respects_Default()
    {
        var policyDefaultFalse = new AuditingPolicy(Options.Create(new AuditingOptions { DefaultAuditServiceMethods = false }));

        var ifaceOverridden = typeof(ISampleService).GetMethod(nameof(ISampleService.InterfaceDisabledButImplAudited))!;
        var ifaceDisabledOnly = typeof(ISampleService).GetMethod(nameof(ISampleService.InterfaceDisabledOnly))!;
        var plainMethod = typeof(ISampleService).GetMethod(nameof(ISampleService.PlainMethod))!;

        Assert.True(policyDefaultFalse.ShouldAuditMethod(ifaceOverridden, typeof(SampleServiceImpl)));
        Assert.False(policyDefaultFalse.ShouldAuditMethod(ifaceDisabledOnly, typeof(SampleServiceImpl)));
        Assert.False(policyDefaultFalse.ShouldAuditMethod(plainMethod, typeof(SampleServiceImpl)));

        var policyDefaultTrue = new AuditingPolicy(Options.Create(new AuditingOptions { DefaultAuditServiceMethods = true }));
        Assert.True(policyDefaultTrue.ShouldAuditMethod(plainMethod, typeof(SampleServiceImpl)));
        Assert.False(policyDefaultTrue.ShouldAuditMethod(ifaceDisabledOnly, typeof(SampleServiceImpl)));
    }

    [Fact]
    public void ShouldAuditEntity_Supports_Empty_OptOut_And_Populated_OptIn_Selectors()
    {
        var optOutPolicy = new AuditingPolicy(Options.Create(new AuditingOptions()));
        Assert.True(optOutPolicy.ShouldAuditEntity(typeof(RegularEntity)));
        Assert.True(optOutPolicy.ShouldAuditEntity(typeof(ExplicitlyAuditedEntity)));
        Assert.False(optOutPolicy.ShouldAuditEntity(typeof(DisabledEntity)));

        var optInOptions = new AuditingOptions();
        optInOptions.EntityHistorySelectors.Add(t => t == typeof(SelectedEntity));
        var optInPolicy = new AuditingPolicy(Options.Create(optInOptions));

        Assert.True(optInPolicy.ShouldAuditEntity(typeof(SelectedEntity)));
        Assert.True(optInPolicy.ShouldAuditEntity(typeof(ExplicitlyAuditedEntity)));
        Assert.False(optInPolicy.ShouldAuditEntity(typeof(RegularEntity)));
        Assert.False(optInPolicy.ShouldAuditEntity(typeof(DisabledEntity)));
    }

    [Fact]
    public void SerializeParameters_Omits_DisableAuditing_And_Redacts_Sensitive_Names_And_Nested_Dto()
    {
        var serializer = new AuditSerializer(Options.Create(new AuditingOptions()));
        var method = typeof(SerializerTargets).GetMethod(nameof(SerializerTargets.UpdateCredentials))!;

        var dto = new CredentialDto
        {
            Username = "alice",
            NewPassword = "super-secret-password",
            ApiKey = "key-12345",
            InternalNote = "do-not-audit",
            Nested = new NestedSecretDto
            {
                DisplayName = "Primary",
                ClientToken = "tok-999"
            }
        };

        var json = serializer.SerializeParameters(method, ["alice", "raw-pass", "hidden-arg", dto]);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("alice", root.GetProperty("username").GetString());
        Assert.Equal("***", root.GetProperty("newPassword").GetString());
        Assert.False(root.TryGetProperty("excludedArg", out _));

        var dtoEl = root.GetProperty("dto");
        Assert.Equal("alice", dtoEl.GetProperty("Username").GetString());
        Assert.Equal("***", dtoEl.GetProperty("NewPassword").GetString());
        Assert.Equal("***", dtoEl.GetProperty("ApiKey").GetString());
        Assert.False(dtoEl.TryGetProperty("InternalNote", out _));

        var nestedEl = dtoEl.GetProperty("Nested");
        Assert.Equal("Primary", nestedEl.GetProperty("DisplayName").GetString());
        Assert.Equal("***", nestedEl.GetProperty("ClientToken").GetString());
    }

    [Fact]
    public void SerializeParameters_Handles_Circular_References_Without_Throwing()
    {
        var serializer = new AuditSerializer(Options.Create(new AuditingOptions()));
        var method = typeof(SerializerTargets).GetMethod(nameof(SerializerTargets.AcceptNode))!;

        var a = new CyclicNode { Name = "A" };
        var b = new CyclicNode { Name = "B", Next = a };
        a.Next = b;

        var json = serializer.SerializeParameters(method, [a]);

        using var doc = JsonDocument.Parse(json);
        var nodeEl = doc.RootElement.GetProperty("node");
        Assert.Equal("A", nodeEl.GetProperty("Name").GetString());
        Assert.Equal("B", nodeEl.GetProperty("Next").GetProperty("Name").GetString());
        Assert.Equal(JsonValueKind.Null, nodeEl.GetProperty("Next").GetProperty("Next").ValueKind);
    }

    [Fact]
    public void SerializeParameters_Skips_IgnoredTypes()
    {
        var serializer = new AuditSerializer(Options.Create(new AuditingOptions()));
        var method = typeof(SerializerTargets).GetMethod(nameof(SerializerTargets.WithIgnoredTypes))!;

        using var stream = new MemoryStream([1, 2, 3]);
        Action callback = () => { };
        var json = serializer.SerializeParameters(method, ["visible", CancellationToken.None, stream, new byte[] { 4, 5 }, callback]);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("visible", root.GetProperty("name").GetString());
        Assert.False(root.TryGetProperty("ct", out _));
        Assert.False(root.TryGetProperty("stream", out _));
        Assert.False(root.TryGetProperty("payload", out _));
        Assert.False(root.TryGetProperty("callback", out _));
    }

    [Fact]
    public void Serializer_Truncates_Parameters_And_Values_With_Deterministic_Suffix()
    {
        var options = new AuditingOptions
        {
            MaxParametersLength = 40,
            MaxPropertyValueLength = 25
        };
        var serializer = new AuditSerializer(Options.Create(options));
        var method = typeof(SerializerTargets).GetMethod(nameof(SerializerTargets.AcceptText))!;

        var longText = new string('x', 200);
        var serializedParams = serializer.SerializeParameters(method, [longText]);
        var serializedValue = serializer.SerializeValue(longText, "Description");
        var redactedValue = serializer.SerializeValue(longText, "DbConnectionString");

        Assert.Equal(40, serializedParams.Length);
        Assert.EndsWith("...[truncated]", serializedParams);

        Assert.NotNull(serializedValue);
        Assert.Equal(25, serializedValue!.Length);
        Assert.EndsWith("...[truncated]", serializedValue);

        Assert.Equal("***", redactedValue);
    }

    [DisableAuditing]
    private sealed class DisabledService
    {
        public void DefaultMethod() { }

        [Audited]
        public void ForcedMethod() { }
    }

    [Audited]
    private sealed class AuditedService
    {
        public void DefaultMethod() { }

        [DisableAuditing]
        public void DisabledMethod() { }
    }

    private interface ISampleService
    {
        [DisableAuditing]
        void InterfaceDisabledButImplAudited();

        [DisableAuditing]
        void InterfaceDisabledOnly();

        void PlainMethod();
    }

    private sealed class SampleServiceImpl : ISampleService
    {
        [Audited]
        public void InterfaceDisabledButImplAudited() { }

        public void InterfaceDisabledOnly() { }

        public void PlainMethod() { }
    }

    private sealed class RegularEntity { }

    private sealed class SelectedEntity { }

    [Audited]
    private sealed class ExplicitlyAuditedEntity { }

    [DisableAuditing]
    private sealed class DisabledEntity { }

    private sealed class NestedSecretDto
    {
        public string DisplayName { get; set; } = string.Empty;

        public string ClientToken { get; set; } = string.Empty;
    }

    private sealed class CredentialDto
    {
        public string Username { get; set; } = string.Empty;

        public string NewPassword { get; set; } = string.Empty;

        public string ApiKey { get; set; } = string.Empty;

        [DisableAuditing]
        public string InternalNote { get; set; } = string.Empty;

        public NestedSecretDto? Nested { get; set; }
    }

    private sealed class CyclicNode
    {
        public string Name { get; set; } = string.Empty;

        public CyclicNode? Next { get; set; }
    }

    private sealed class SerializerTargets
    {
        public void UpdateCredentials(
            string username,
            string newPassword,
            [DisableAuditing] string excludedArg,
            CredentialDto dto)
        {
        }

        public void AcceptNode(CyclicNode node) { }

        public void WithIgnoredTypes(string name, CancellationToken ct, Stream stream, byte[] payload, Action callback) { }

        public void AcceptText(string text) { }
    }
}
