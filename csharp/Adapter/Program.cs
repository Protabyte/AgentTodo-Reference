using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentTodo.Priority;

namespace AgentTodo.Adapter;

internal static class Program
{
    private const int AdapterFailure = 2;
    private const int UnexpectedSubjectOutcome = 3;

    // Only used to report other native return types, not to transform fixture bytes.
    // Retain a floating/decimal spelling instead of letting a serializer write 20.0 as 20.
    private static readonly JsonSerializerOptions NativeValueOptions = new()
    {
        IncludeFields = true,
        Converters = { new NativeDoubleConverter(), new NativeFloatConverter(), new NativeDecimalConverter() }
    };

    public static int Main(string[] args)
    {
        byte[] bytes;
        IScoreSubject subject;
        try
        {
            if (args.Length != 2 && args.Length != 5 || args.Length == 5 && args[2] != "--subject")
            {
                Console.Error.WriteLine("Usage: AgentTodo.Adapter FIXTURE SHA256 [--subject ASSEMBLY TYPE]");
                return AdapterFailure;
            }

            // Digest verification belongs to the adapter, not the subject.
            byte[] expected = ParseDigest(args[1]);
            bytes = File.ReadAllBytes(args[0]);
            byte[] actual = SHA256.HashData(bytes);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new
                {
                    adapterError = "digest-mismatch",
                    expected = Convert.ToHexString(expected).ToLowerInvariant(),
                    actual = Convert.ToHexString(actual).ToLowerInvariant()
                }));
                return AdapterFailure;
            }
            subject = args.Length == 2 ? new PrioritySubject() : LoadSubject(args[3], args[4]);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new
            {
                adapterError = "setup-error",
                error = DescribeError(error)
            }));
            return AdapterFailure;
        }

        object? result;
        try
        {
            // The only subject invocation. This wraps the same array; no decode, parse,
            // repair, filtering, copy, re-encoding, or normalization occurs here.
            result = subject.Score(bytes);
        }
        catch (InvalidInputException)
        {
            Console.WriteLine("{\"failure\":\"invalid-input\"}");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                unexpected = "subject-exception",
                error = DescribeError(error)
            }));
            return UnexpectedSubjectOutcome;
        }

        if (result is ScoreResult native)
        {
            // A native result is written verbatim; even incorrect score/class values are
            // not compared, repaired, or rejected by the adapter.
            Console.WriteLine(JsonSerializer.Serialize(new { result = native }));
            return 0;
        }

        // A different native return is outside the binding's result type. Record it
        // separately, without projecting it into the schema-shaped observation.
        string? runtimeType = result?.GetType().AssemblyQualifiedName;
        try
        {
            JsonElement nativeValue = JsonSerializer.SerializeToElement(result,
                result?.GetType() ?? typeof(object), NativeValueOptions);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                unexpected = "native-return",
                runtimeType,
                nativeValue
            }));
        }
        catch (Exception error)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                unexpected = "native-return",
                runtimeType,
                recordingError = DescribeError(error)
            }));
        }
        return UnexpectedSubjectOutcome;
    }

    private static object DescribeError(Exception error) => new
    {
        type = error.GetType().AssemblyQualifiedName,
        message = error.Message,
        detail = error.ToString()
    };

    private static byte[] ParseDigest(string value)
    {
        if (value.StartsWith("sha256:", StringComparison.Ordinal))
            value = value[7..];
        if (value.Length != 64)
            throw new FormatException("SHA-256 must contain exactly 64 hexadecimal digits.");
        return Convert.FromHexString(value);
    }

    private static IScoreSubject LoadSubject(string path, string name)
    {
        Assembly assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
        Type type = assembly.GetType(name, throwOnError: true)!;
        if (Activator.CreateInstance(type) is not IScoreSubject subject)
            throw new InvalidOperationException("The replacement must implement IScoreSubject.");
        return subject;
    }

    private static void WriteReal(Utf8JsonWriter writer, string spelling, string runtimeType, bool finite)
    {
        if (!finite)
        {
            // JSON has no NaN or infinities; tag these rather than coercing them to a score.
            writer.WriteStartObject();
            writer.WriteString("nativeType", runtimeType);
            writer.WriteString("nativeValue", spelling);
            writer.WriteEndObject();
            return;
        }
        if (!spelling.Contains('.') && !spelling.Contains('e') && !spelling.Contains('E'))
            spelling += ".0";
        writer.WriteRawValue(spelling);
    }

    private sealed class NativeDoubleConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            WriteReal(writer, value.ToString("R", CultureInfo.InvariantCulture), "System.Double", double.IsFinite(value));
    }

    private sealed class NativeFloatConverter : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
            WriteReal(writer, value.ToString("R", CultureInfo.InvariantCulture), "System.Single", float.IsFinite(value));
    }

    private sealed class NativeDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            WriteReal(writer, value.ToString(CultureInfo.InvariantCulture), "System.Decimal", true);
    }
}
