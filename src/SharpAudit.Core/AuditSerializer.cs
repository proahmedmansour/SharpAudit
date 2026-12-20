using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using Microsoft.Extensions.Options;

namespace SharpAudit.Core;

/// <summary>
/// Default <see cref="IAuditSerializer"/> implementation using <see cref="System.Text.Json"/> with
/// sensitive-data redaction, ignored-type filtering, and length truncation.
/// </summary>
public sealed class AuditSerializer : IAuditSerializer
{
    private const string RedactedValue = "***";
    private const string TruncationSuffix = "...[truncated]";
    private const int DefaultMaxDepth = 8;

    private readonly AuditingOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditSerializer"/> class.
    /// </summary>
    /// <param name="options">The audit logging options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is <see langword="null"/>.</exception>
    public AuditSerializer(IOptions<AuditingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _jsonOptions = CreateJsonSerializerOptions();
    }

    /// <inheritdoc />
    public bool IsSensitiveName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        foreach (var sensitive in _options.SensitivePropertyNames)
        {
            if (!string.IsNullOrEmpty(sensitive) &&
                name.Contains(sensitive, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="methodInfo"/> or <paramref name="arguments"/> is <see langword="null"/>.</exception>
    public string SerializeParameters(MethodInfo methodInfo, object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(methodInfo);
        ArgumentNullException.ThrowIfNull(arguments);

        var parameters = methodInfo.GetParameters();
        if (parameters.Length == 0 || arguments.Length == 0)
        {
            return "{}";
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var count = Math.Min(parameters.Length, arguments.Length);

        for (var i = 0; i < count; i++)
        {
            var parameter = parameters[i];
            if (parameter.IsDefined(typeof(DisableAuditingAttribute), inherit: true))
            {
                continue;
            }

            if (IsIgnoredType(parameter.ParameterType))
            {
                continue;
            }

            var value = arguments[i];
            if (value is not null && IsIgnoredType(value.GetType()))
            {
                continue;
            }

            var parameterName = parameter.Name ?? $"arg{i}";
            result[parameterName] = IsSensitiveName(parameterName)
                ? RedactedValue
                : value;
        }

        var json = SerializeToJson(result, typeof(Dictionary<string, object?>));
        return Truncate(json, _options.MaxParametersLength);
    }

    /// <inheritdoc />
    public string? SerializeValue(object? value, string? propertyName = null)
    {
        if (!string.IsNullOrEmpty(propertyName) && IsSensitiveName(propertyName))
        {
            return RedactedValue;
        }

        if (value is null)
        {
            return null;
        }

        var runtimeType = value.GetType();
        if (IsIgnoredType(runtimeType))
        {
            return null;
        }

        if (value is string stringValue)
        {
            return Truncate(stringValue, _options.MaxPropertyValueLength);
        }

        var json = SerializeToJson(value, runtimeType);
        return Truncate(json, _options.MaxPropertyValueLength);
    }

    private bool IsIgnoredType(Type type)
    {
        var effectiveType = Nullable.GetUnderlyingType(type) ?? type;

        foreach (var ignoredType in _options.IgnoredTypes)
        {
            if (ignoredType.IsAssignableFrom(effectiveType))
            {
                return true;
            }
        }

        return false;
    }

    private string SerializeToJson(object value, Type inputType)
    {
        try
        {
            return JsonSerializer.Serialize(value, inputType, _jsonOptions);
        }
        catch (JsonException)
        {
            return "{}";
        }
        catch (NotSupportedException)
        {
            return "{}";
        }
    }

    private JsonSerializerOptions CreateJsonSerializerOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(ApplyAuditTypeRules);

        var options = new JsonSerializerOptions
        {
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            MaxDepth = DefaultMaxDepth,
            TypeInfoResolver = resolver
        };

        options.Converters.Add(new IgnoredTypeJsonConverterFactory(IsIgnoredType));
        options.Converters.Add(new SensitiveStringDictionaryConverterFactory(IsSensitiveName, IsIgnoredType));

        return options;
    }

    private void ApplyAuditTypeRules(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
        {
            var property = typeInfo.Properties[i];

            if (property.AttributeProvider is not null &&
                property.AttributeProvider.IsDefined(typeof(DisableAuditingAttribute), inherit: true))
            {
                typeInfo.Properties.RemoveAt(i);
                continue;
            }

            if (IsIgnoredType(property.PropertyType))
            {
                typeInfo.Properties.RemoveAt(i);
                continue;
            }

            var memberName = (property.AttributeProvider as MemberInfo)?.Name;
            if (IsSensitiveName(property.Name) ||
                (!string.IsNullOrEmpty(memberName) && IsSensitiveName(memberName)))
            {
                var converterType = typeof(RedactingJsonConverter<>).MakeGenericType(property.PropertyType);
                property.CustomConverter = (JsonConverter?)Activator.CreateInstance(converterType);
            }
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        if (maxLength <= 0)
        {
            return string.Empty;
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        if (maxLength <= TruncationSuffix.Length)
        {
            return value[..maxLength];
        }

        return string.Concat(value.AsSpan(0, maxLength - TruncationSuffix.Length), TruncationSuffix);
    }

    private sealed class RedactingJsonConverter<T> : JsonConverter<T>
    {
        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => throw new NotSupportedException("AuditSerializer only supports serialization.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
            => writer.WriteStringValue(RedactedValue);
    }

    private sealed class IgnoredTypeJsonConverterFactory : JsonConverterFactory
    {
        private readonly Func<Type, bool> _isIgnoredType;

        public IgnoredTypeJsonConverterFactory(Func<Type, bool> isIgnoredType)
        {
            _isIgnoredType = isIgnoredType;
        }

        public override bool CanConvert(Type typeToConvert) => _isIgnoredType(typeToConvert);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            var converterType = typeof(NullWritingJsonConverter<>).MakeGenericType(typeToConvert);
            return (JsonConverter)Activator.CreateInstance(converterType)!;
        }

        private sealed class NullWritingJsonConverter<T> : JsonConverter<T>
        {
            public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                => throw new NotSupportedException("AuditSerializer only supports serialization.");

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
                => writer.WriteNullValue();
        }
    }

    private sealed class SensitiveStringDictionaryConverterFactory : JsonConverterFactory
    {
        private readonly Func<string, bool> _isSensitiveName;
        private readonly Func<Type, bool> _isIgnoredType;

        public SensitiveStringDictionaryConverterFactory(
            Func<string, bool> isSensitiveName,
            Func<Type, bool> isIgnoredType)
        {
            _isSensitiveName = isSensitiveName;
            _isIgnoredType = isIgnoredType;
        }

        public override bool CanConvert(Type typeToConvert)
        {
            if (!typeToConvert.IsGenericType)
            {
                return false;
            }

            var genericDefinition = typeToConvert.GetGenericTypeDefinition();
            if (genericDefinition != typeof(Dictionary<,>) &&
                genericDefinition != typeof(IDictionary<,>) &&
                genericDefinition != typeof(IReadOnlyDictionary<,>))
            {
                return false;
            }

            return typeToConvert.GetGenericArguments()[0] == typeof(string);
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            var valueType = typeToConvert.GetGenericArguments()[1];
            var converterType = typeof(SensitiveStringDictionaryConverter<,>).MakeGenericType(typeToConvert, valueType);
            return (JsonConverter)Activator.CreateInstance(converterType, _isSensitiveName, _isIgnoredType)!;
        }

        private sealed class SensitiveStringDictionaryConverter<TDict, TValue> : JsonConverter<TDict>
            where TDict : IEnumerable<KeyValuePair<string, TValue>>
        {
            private readonly Func<string, bool> _isSensitiveName;
            private readonly Func<Type, bool> _isIgnoredType;

            public SensitiveStringDictionaryConverter(
                Func<string, bool> isSensitiveName,
                Func<Type, bool> isIgnoredType)
            {
                _isSensitiveName = isSensitiveName;
                _isIgnoredType = isIgnoredType;
            }

            public override TDict? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                => throw new NotSupportedException("AuditSerializer only supports serialization.");

            public override void Write(Utf8JsonWriter writer, TDict value, JsonSerializerOptions options)
            {
                writer.WriteStartObject();

                foreach (var kvp in value)
                {
                    if (_isSensitiveName(kvp.Key))
                    {
                        writer.WriteString(kvp.Key, RedactedValue);
                        continue;
                    }

                    if (kvp.Value is not null && _isIgnoredType(kvp.Value.GetType()))
                    {
                        continue;
                    }

                    writer.WritePropertyName(kvp.Key);
                    if (kvp.Value is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        JsonSerializer.Serialize(writer, kvp.Value, kvp.Value.GetType(), options);
                    }
                }

                writer.WriteEndObject();
            }
        }
    }
}
