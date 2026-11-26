using System.Text.Json;
using System.Text.Json.Serialization;
using LanguageExt;

namespace ErsatzTV.Serialization;

public sealed class OptionJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Option<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        Type innerType = typeToConvert.GetGenericArguments()[0];
        Type converterType = typeof(OptionJsonConverter<>).MakeGenericType(innerType);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    private sealed class OptionJsonConverter<T> : JsonConverter<Option<T>>
    {
        public override Option<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return Option<T>.None;
            }

            T value = JsonSerializer.Deserialize<T>(ref reader, options);
            return Prelude.Optional(value);
        }

        public override void Write(Utf8JsonWriter writer, Option<T> value, JsonSerializerOptions options) =>
            value.Match(
                Some: v => JsonSerializer.Serialize(writer, v, options),
                None: writer.WriteNullValue);
    }
}
