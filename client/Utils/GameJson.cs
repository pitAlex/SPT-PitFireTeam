using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using EFT;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using SPTushonka.Reflection.Il2Cpp;

namespace pitTeam.Utils
{
    internal static class GameJson
    {
        internal static readonly JsonSerializerOptions Options = new()
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Converters = { new GameObjectConverterFactory() }
        };

        internal static string Serialize<T>(T value, JsonSerializerOptions? options = null) =>
            JsonSerializer.Serialize(value, options ?? Options);

        internal static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

        internal static string SerializeNative(Il2CppObjectBase value)
        {
            using var attachment = MainThread.AttachToIl2Cpp();
            return Newtonsoft.Json.JsonConvert.SerializeObject(value.Cast<Il2CppSystem.Object>(), EftJsonConverters.Converters);
        }

        internal static T? DeserializeNative<T>(string json) where T : Il2CppObjectBase
        {
            using var attachment = MainThread.AttachToIl2Cpp();
            return Newtonsoft.Json.JsonConvert.DeserializeObject(json, Il2CppType.Of<T>(), EftJsonConverters.Converters)?.TryCast<T>();
        }

        private sealed class GameObjectConverterFactory : JsonConverterFactory
        {
            public override bool CanConvert(Type typeToConvert) => typeof(Il2CppObjectBase).IsAssignableFrom(typeToConvert);

            public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
                (JsonConverter)Activator.CreateInstance(typeof(GameObjectConverter<>).MakeGenericType(typeToConvert), true)!;
        }

        private sealed class GameObjectConverter<T> : JsonConverter<T> where T : Il2CppObjectBase
        {
            public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                using var value = JsonDocument.ParseValue(ref reader);
                return DeserializeNative<T>(value.RootElement.GetRawText());
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
                writer.WriteRawValue(SerializeNative(value));
        }
    }
}
